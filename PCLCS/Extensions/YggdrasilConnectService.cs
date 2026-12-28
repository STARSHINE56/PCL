using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace PCLCS;

/// <summary>
/// 外置皮肤站快捷预设（LittleSkin 等）与 Yggdrasil Connect (OAuth 2.0 PKCE / Device Code) 免密浏览器授权登录服务。
/// </summary>
public static class YggdrasilConnectService {

    public const string LittleSkinApiRoot = "https://littleskin.cn/api/yggdrasil";
    public const string LittleSkinRegisterUrl = "https://littleskin.cn/auth/register";
    public const string LittleSkinName = "LittleSkin";
    public const string DefaultSharedClientId = "bb147228-ef27-46c8-b9f8-5276d297131d";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient() {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("STARSHINE-Launcher/1.0.2");
        return c;
    }

    public sealed class OAuthSessionResult {
        public bool Success { get; set; }
        public bool ServerUnsupported { get; set; }
        public string ErrorMessage { get; set; } = "";
        public string AccessToken { get; set; } = "";
        public string ClientToken { get; set; } = "";
        public string SelectedProfileId { get; set; } = "";
        public string SelectedProfileName { get; set; } = "";
        public string UserDisplayEmail { get; set; } = "";
        public List<(string Id, string Name)> AvailableProfiles { get; set; } = new();
    }

    public sealed class OidcEndpoints {
        public string Issuer { get; set; } = "";
        public string AuthorizationEndpoint { get; set; } = "";
        public string TokenEndpoint { get; set; } = "";
        public string DeviceAuthorizationEndpoint { get; set; } = "";
        public string UserInfoEndpoint { get; set; } = "";
        public string SharedClientId { get; set; } = DefaultSharedClientId;
    }

    /// <summary>
    /// 探测皮肤站 Yggdrasil API 根路径是否支持 Yggdrasil Connect (meta.feature.openid_configuration)。
    /// </summary>
    public static async Task<OidcEndpoints?> DiscoverEndpointsAsync(string yggdrasilApiRoot, CancellationToken ct = default) {
        string root = (yggdrasilApiRoot ?? "").Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(root)) return null;
        if (root.EndsWith("/authserver", StringComparison.OrdinalIgnoreCase)) {
            root = root.Substring(0, root.Length - "/authserver".Length);
        }

        string? oidcConfigUrl = null;
        string sharedCid = DefaultSharedClientId;

        try {
            string metaJson = await Http.GetStringAsync(root).ConfigureAwait(false);
            var obj = JObject.Parse(metaJson);
            var meta = obj["meta"] as JObject;
            var feat = meta?["feature.openid_configuration_url"]?.Value<string>()
                       ?? meta?["feature.openid_configuration"]?.Value<string>();
            if (!string.IsNullOrWhiteSpace(feat)) {
                oidcConfigUrl = feat!;
            }
            string? cid = meta?["feature.oauth2_client_id"]?.Value<string>()
                          ?? meta?["oauth2_client_id"]?.Value<string>();
            if (!string.IsNullOrWhiteSpace(cid)) sharedCid = cid!;
        } catch { }

        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(oidcConfigUrl)) candidates.Add(oidcConfigUrl!);
        candidates.Add(root + "/.well-known/openid-configuration");
        if (Uri.TryCreate(root, UriKind.Absolute, out var baseUri)) {
            candidates.Add($"{baseUri.Scheme}://{baseUri.Authority}/.well-known/openid-configuration");
        }

        foreach (string url in candidates) {
            try {
                using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                var cfg = JObject.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
                string authEp = cfg["authorization_endpoint"]?.Value<string>() ?? "";
                string tokenEp = cfg["token_endpoint"]?.Value<string>() ?? "";
                if (!string.IsNullOrWhiteSpace(authEp) && !string.IsNullOrWhiteSpace(tokenEp)) {
                    return new OidcEndpoints {
                        Issuer = cfg["issuer"]?.Value<string>() ?? root,
                        AuthorizationEndpoint = authEp,
                        TokenEndpoint = tokenEp,
                        DeviceAuthorizationEndpoint = cfg["device_authorization_endpoint"]?.Value<string>() ?? "",
                        UserInfoEndpoint = cfg["userinfo_endpoint"]?.Value<string>() ?? "",
                        SharedClientId = cfg["shared_client_id"]?.Value<string>() ?? sharedCid
                    };
                }
            } catch { }
        }
        return null;
    }

    /// <summary>
    /// 通过本地回环 PKCE 浏览器授权完成 Yggdrasil Connect 登录，全程无需在启动器输入皮肤站明文密码。
    /// </summary>
    public static async Task<OAuthSessionResult> LoginViaBrowserPkceAsync(
        string yggdrasilApiRoot,
        IProgress<string>? progress = null,
        CancellationToken ct = default) {

        progress?.Report("正在探测皮肤站 Yggdrasil Connect (OAuth 2.0) 配置……");
        var ep = await DiscoverEndpointsAsync(yggdrasilApiRoot, ct).ConfigureAwait(false);
        if (ep is null) {
            return new OAuthSessionResult {
                Success = false,
                ServerUnsupported = true,
                ErrorMessage = "当前皮肤站尚未开启 Yggdrasil Connect (OpenID Connect) 浏览器授权扩展，请直接使用邮箱与密码（或皮肤站令牌）登录。"
            };
        }

        int port = FindFreeLocalPort();
        string redirectUri = $"http://127.0.0.1:{port}/callback/";
        string codeVerifier = GenerateBase64UrlRandom(32);
        string codeChallenge = ComputeS256Challenge(codeVerifier);
        string state = GenerateBase64UrlRandom(16);

        using var listener = new HttpListener();
        listener.Prefixes.Add(redirectUri);
        listener.Start();

        string scope = Uri.EscapeDataString("openid Yggdrasil.PlayerProfiles.Select Yggdrasil.Server.Join");
        string authUrl = $"{ep.AuthorizationEndpoint}?client_id={Uri.EscapeDataString(ep.SharedClientId)}" +
                         $"&response_type=code&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
                         $"&scope={scope}&state={Uri.EscapeDataString(state)}" +
                         $"&code_challenge={Uri.EscapeDataString(codeChallenge)}&code_challenge_method=S256";

        progress?.Report("已在默认浏览器打开皮肤站授权页，请在网页中确认授权……");
        Process.Start(new ProcessStartInfo { FileName = authUrl, UseShellExecute = true });

        using var reg = ct.Register(() => { try { listener.Stop(); } catch { } });
        HttpListenerContext ctx;
        try {
            ctx = await listener.GetContextAsync().ConfigureAwait(false);
        } catch (Exception) when (ct.IsCancellationRequested) {
            throw new OperationCanceledException(ct);
        }

        string? code = ctx.Request.QueryString["code"];
        string? returnedState = ctx.Request.QueryString["state"];
        string? err = ctx.Request.QueryString["error"];

        string html = string.IsNullOrEmpty(err) && !string.IsNullOrEmpty(code)
            ? "<html><meta charset='utf-8'><body style='font-family:sans-serif;text-align:center;padding:48px'><h2>授权成功</h2><p>已返回 STARSHINE Launcher完成登录，现在可以关闭此标签页。</p></body></html>"
            : $"<html><meta charset='utf-8'><body style='font-family:sans-serif;text-align:center;padding:48px'><h2>授权未完成</h2><p>{WebUtility.HtmlEncode(err ?? "未获取到授权码")}</p></body></html>";
        byte[] htmlBytes = Encoding.UTF8.GetBytes(html);
        ctx.Response.ContentType = "text/html; charset=utf-8";
        ctx.Response.ContentLength64 = htmlBytes.Length;
        await ctx.Response.OutputStream.WriteAsync(htmlBytes, 0, htmlBytes.Length, ct).ConfigureAwait(false);
        ctx.Response.Close();
        listener.Stop();

        if (!string.IsNullOrEmpty(err) || string.IsNullOrEmpty(code)) {
            return new OAuthSessionResult { Success = false, ErrorMessage = $"网页授权返回错误：{err ?? "未收到 code"}" };
        }
        if (!string.Equals(state, returnedState, StringComparison.Ordinal)) {
            return new OAuthSessionResult { Success = false, ErrorMessage = "OAuth state 校验不一致，已中止本次登录。" };
        }

        progress?.Report("正在向皮肤站换取 Yggdrasil 访问令牌……");
        var form = new FormUrlEncodedContent(new Dictionary<string, string> {
            ["grant_type"] = "authorization_code",
            ["client_id"] = ep.SharedClientId,
            ["code"] = code!,
            ["redirect_uri"] = redirectUri,
            ["code_verifier"] = codeVerifier
        });

        using var tokenResp = await Http.PostAsync(ep.TokenEndpoint, form, ct).ConfigureAwait(false);
        string tokenBody = await tokenResp.Content.ReadAsStringAsync().ConfigureAwait(false);
        if (!tokenResp.IsSuccessStatusCode) {
            return new OAuthSessionResult { Success = false, ErrorMessage = $"换取令牌失败 (HTTP {(int)tokenResp.StatusCode})：{tokenBody}" };
        }

        var tokenObj = JObject.Parse(tokenBody);
        string accessToken = tokenObj["access_token"]?.Value<string>() ?? "";
        if (string.IsNullOrWhiteSpace(accessToken)) {
            return new OAuthSessionResult { Success = false, ErrorMessage = "皮肤站未返回有效的 access_token。" };
        }

        string clientToken = Guid.NewGuid().ToString("N");
        var res = new OAuthSessionResult {
            Success = true,
            AccessToken = accessToken,
            ClientToken = clientToken,
            UserDisplayEmail = "Yggdrasil Connect 浏览器授权"
        };

        // 解析 JWT id_token 或 selected_profile / 调用 /authserver/refresh 获取绑定角色
        TryExtractProfileFromTokenResponse(tokenObj, res);
        if (string.IsNullOrEmpty(res.SelectedProfileId)) {
            await TryPopulateProfileViaYggdrasilRefreshAsync(yggdrasilApiRoot, res, ct).ConfigureAwait(false);
        }

        if (string.IsNullOrEmpty(res.SelectedProfileId)) {
            return new OAuthSessionResult {
                Success = false,
                ErrorMessage = "已获得 OAuth 令牌，但未能解析到绑定的游戏角色，请确认已在皮肤站创建并选择了角色。"
            };
        }

        return res;
    }

    private static void TryExtractProfileFromTokenResponse(JObject tokenObj, OAuthSessionResult res) {
        if (tokenObj["selected_profile"] is JObject sp) {
            res.SelectedProfileId = (sp["id"]?.Value<string>() ?? "").Replace("-", "");
            res.SelectedProfileName = sp["name"]?.Value<string>() ?? "";
        }
        string? idToken = tokenObj["id_token"]?.Value<string>();
        if (!string.IsNullOrWhiteSpace(idToken)) {
            var parts = idToken!.Split('.');
            if (parts.Length >= 2) {
                try {
                    string payload = parts[1].Replace('-', '+').Replace('_', '/');
                    switch (payload.Length % 4) {
                        case 2: payload += "=="; break;
                        case 3: payload += "="; break;
                    }
                    var claims = JObject.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
                    res.UserDisplayEmail = claims["email"]?.Value<string>()
                                           ?? claims["preferred_username"]?.Value<string>()
                                           ?? claims["sub"]?.Value<string>()
                                           ?? res.UserDisplayEmail;
                    if (string.IsNullOrEmpty(res.SelectedProfileId) && claims["selected_profile"] is JObject csp) {
                        res.SelectedProfileId = (csp["id"]?.Value<string>() ?? "").Replace("-", "");
                        res.SelectedProfileName = csp["name"]?.Value<string>() ?? "";
                    }
                    if (string.IsNullOrEmpty(res.SelectedProfileId) && claims["yggdrasil_profile"] is JObject ysp) {
                        res.SelectedProfileId = (ysp["id"]?.Value<string>() ?? "").Replace("-", "");
                        res.SelectedProfileName = ysp["name"]?.Value<string>() ?? "";
                    }
                } catch { }
            }
        }
    }

    private static async Task TryPopulateProfileViaYggdrasilRefreshAsync(string yggdrasilApiRoot, OAuthSessionResult res, CancellationToken ct) {
        try {
            string root = yggdrasilApiRoot.Trim().TrimEnd('/');
            string authBase = root.EndsWith("/authserver", StringComparison.OrdinalIgnoreCase) ? root : root + "/authserver";
            var reqBody = new JObject {
                ["accessToken"] = res.AccessToken,
                ["requestUser"] = true
            };
            using var content = new StringContent(reqBody.ToString(Newtonsoft.Json.Formatting.None), Encoding.UTF8, "application/json");
            using var resp = await Http.PostAsync(authBase + "/refresh", content, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return;
            var obj = JObject.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
            res.AccessToken = obj["accessToken"]?.Value<string>() ?? res.AccessToken;
            res.ClientToken = obj["clientToken"]?.Value<string>() ?? res.ClientToken;
            if (obj["selectedProfile"] is JObject sp) {
                res.SelectedProfileId = (sp["id"]?.Value<string>() ?? "").Replace("-", "");
                res.SelectedProfileName = sp["name"]?.Value<string>() ?? "";
            } else if (obj["availableProfiles"] is JArray arr && arr.Count > 0 && arr[0] is JObject first) {
                res.SelectedProfileId = (first["id"]?.Value<string>() ?? "").Replace("-", "");
                res.SelectedProfileName = first["name"]?.Value<string>() ?? "";
            }
        } catch { }
    }

    private static int FindFreeLocalPort() {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static string GenerateBase64UrlRandom(int byteCount) {
        byte[] bytes = new byte[byteCount];
        using (var rng = RandomNumberGenerator.Create()) {
            rng.GetBytes(bytes);
        }
        return Base64UrlEncode(bytes);
    }

    private static string ComputeS256Challenge(string verifier) {
        using var sha = SHA256.Create();
        return Base64UrlEncode(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
    }

    private static string Base64UrlEncode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
