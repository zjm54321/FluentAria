# FluentAria

[![License: GPL-3.0](https://img.shields.io/badge/License-GPL--3.0-blue.svg)](LICENSE)
![Windows](https://img.shields.io/badge/Windows-11-0078D4)
![Version](https://img.shields.io/badge/version-1.2612.1.0-005FB8)

Windows 11 原生下载管理器：WinUI 3 / Fluent Design 界面，内置 **aria2-next** 下载引擎。

A native Windows download manager with a Windows 11 Store-style WinUI 3 interface and a built-in **aria2-next** engine.

## 功能 / Features

- **原生 Fluent 界面**：Windows 11 风格导航、任务列表与设置体验，无需浏览器前端。 / Native WinUI 3 navigation, task management and settings, without a browser frontend.
- **内置下载引擎**：自动管理 aria2-next，从 GitHub 获取引擎更新，使用 SHA-256 校验下载内容。 / Managed aria2-next engine with automatic GitHub updates and SHA-256 verification.
- **AriaNg 1:1 功能对齐**：任务操作、任务详情及 aria2 设置按 AriaNg 的功能范围实现。 / AriaNg-aligned, 1:1 task operations, task details and aria2 settings.
- **系统关联**：注册 `.torrent`、`.metalink`、`.meta4` 文件及 `magnet:`、`ed2k:` 协议，默认应用由 Windows 用户选择。 / File and protocol associations, with default handlers controlled by Windows.
- **下载不中断**：下载期间可防止系统休眠；支持系统托盘与后台运行，注重低内存占用。 / Sleep prevention during downloads, tray integration and memory-conscious background operation.

## 安装 MSIX / Install MSIX

推荐 Windows 11，支持 x64 与 ARM64。包清单的最低系统版本为 Windows 10 2004（19041）。

Windows 11 is recommended; x64 and ARM64 packages are supported. The manifest minimum is Windows 10 version 2004 (build 19041).

1. 从项目发布页面获取与设备架构匹配的、**已签名**的 `.msix` 或 `.msixbundle`，以及随包提供的依赖。 / Obtain a **signed** package for your architecture and its accompanying dependencies from the project's releases.
2. 安装所需的 Microsoft Windows App SDK Runtime 框架包（若发布包提供 `Dependencies`，先安装相应架构的依赖）。.NET 发布配置为自包含，Windows App SDK 使用系统框架 MSIX。 / Install the matching Microsoft Windows App SDK Runtime framework dependencies. The .NET publish profiles are self-contained; Windows App SDK remains framework-dependent.
3. 双击安装包，用“应用安装程序”完成安装；也可在 PowerShell 执行（替换为实际文件名）： / Open the package with App Installer, or use PowerShell with the actual filename:

   ```powershell
   Add-AppxPackage -Path .\FluentAria.msix
   ```

自签名测试包必须先信任发布者证书：仅对来源已核实的 `.cer`，在管理员 PowerShell 中执行 `Import-Certificate -FilePath .\FluentAria.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople`。安装后可在 Windows“设置 → 应用 → 默认应用”中选择关联，在应用设置中选择是否开机启动。

For self-signed test packages, trust the verified publisher certificate first using the elevated PowerShell command above. Choose file/protocol defaults in Windows Settings → Apps → Default apps; startup is opt-in.

## 从源码构建 / Build from source

需要 Windows、PowerShell 7、Visual Studio 18（MSBuild、.NET 桌面与 WinUI 开发工具）、Windows SDK 10.0.22621.0，以及 `global.json` 指定的 **.NET SDK 11.0.100**（允许同版本系列的较新 feature band）。

Requirements: Windows, PowerShell 7, Visual Studio 18 with MSBuild and .NET/WinUI development tools, Windows SDK 10.0.22621.0, and **.NET SDK 11.0.100** or a compatible newer feature band selected by `global.json`.

在仓库根目录运行 PowerShell： / Run PowerShell from the repository root:

```powershell
pwsh -NoProfile -File scripts/gen_icons.ps1

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$msbuild = & $vswhere -latest -prerelease -version '[18.0,19.0)' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
& $msbuild src\FluentAria.App\FluentAria.App.csproj /restore /t:Build /m /nologo /p:Configuration=Debug /p:Platform=x64 /v:minimal
```

ARM64 构建将 `Platform` 改为 `ARM64`。普通构建生成 MSIX 打包 recipe，但默认不生成或签名安装包。生成未签名的 Release MSIX：

For ARM64, use `Platform=ARM64`. Normal builds generate the MSIX recipe without creating or signing an installer. To generate an unsigned Release MSIX:

```powershell
& $msbuild src\FluentAria.App\FluentAria.App.csproj /restore /t:Build /m /p:Configuration=Release /p:Platform=x64 /p:GenerateAppxPackageOnBuild=true /p:UapAppxPackageBuildMode=SideloadOnly /p:AppxBundle=Never /p:AppxPackageSigningEnabled=false
```

侧载前需使用受信任、主体为 `CN=FluentAria` 的证书签名；不要将私钥提交到仓库。发布配置位于 `src/FluentAria.App/Properties/PublishProfiles/`；图标与所有 MSIX 视觉资源由 `scripts/gen_icons.ps1` 从同一 1024×1024 Fluent Azure 主图生成。

Sign sideload packages with a trusted certificate whose subject matches `CN=FluentAria`; never commit private keys. Publish profiles are in `src/FluentAria.App/Properties/PublishProfiles/`. The icon generator preserves the 1024×1024 Fluent Azure design and generates all MSIX visual assets.

## 许可证 / License

本项目采用 **GNU General Public License v3.0（GPL-3.0）**，完整条款见 [LICENSE](LICENSE)。分发修改版或二进制时，请遵守 GPL 的源码提供与许可要求。第三方组件（包括 aria2-next）遵循各自许可证。

Licensed under **GNU General Public License v3.0 (GPL-3.0)**; see [LICENSE](LICENSE). Redistribution of modified or binary versions must satisfy the GPL's source and licensing requirements. Third-party components, including aria2-next, retain their respective licenses.
