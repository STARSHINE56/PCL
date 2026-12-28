# STARSHINE Launcher

[![Release](https://img.shields.io/github/v/release/STARSHINE56/PCL?style=flat&label=Release&color=1F883D)](https://github.com/STARSHINE56/PCL/releases/latest)
[![Issues](https://img.shields.io/github/issues/STARSHINE56/PCL?style=flat&label=Issues)](https://github.com/STARSHINE56/PCL/issues)

**SHL**（STARSHINE Launcher）是一款简洁、高效的 Minecraft Java 版启动器，支持原有游戏环境无缝衔接、后台全自动优化与多启动器整合包导入。

## 下载使用

前往 **[Releases 页面](https://github.com/STARSHINE56/PCL/releases/latest)** 下载最新单文件程序 `SHL.exe`，在 Windows 10 / 11（`.NET Framework 4.8`）下直接运行即可。

## 核心特性

- **无缝环境衔接**：首次启动自动识别并导入本机已有 `.minecraft` 目录、版本配置、Java 运行时与独立加密账号凭据。
- **后台自动化引擎**：自动测速优选下载源（无密钥自动切换 MCIM 镜像）、跨实例同步服务器列表与常用键位设置、空闲清理过期日志与临时缓存。
- **模组预检与快照**：启动游戏前自动保存轻量配置快照，并预检模组缺失前置、重复文件与不兼容冲突。
- **多生态实例导入**：支持 `.mrpack` 整合包远程模组并发拉取，以及 Prism、MultiMC、HMCL、Modrinth App、Axolotl 本地实例导入。
- **登录与界面体验**：支持微软正版登录、LittleSkin 快捷接入与 Yggdrasil Connect 网页授权；内置 15 套主题配色与免限流一键平滑更新。

## 构建说明

- 环境要求：Windows 10/11、Visual Studio 2022（含 `.NET 桌面开发` 工作负载，目标框架 `.NET Framework 4.8`）
- 命令行构建：
  ```powershell
  dotnet restore PCLCS\PCLCS.csproj
  msbuild "Plain Craft Launcher 2\Plain Craft Launcher 2.vbproj" -p:Configuration=Release
  ```

## 许可证

本项目遵循 [LICENCE](./LICENCE) 中的开源许可协议。
