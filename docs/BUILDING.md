# 从源码构建

需要 Windows x64、Visual Studio 2026 的 x64 MSBuild，以及 .NET Framework 4.8 开发引用程序集。运行扩展还需要 MSVC x64 和 Windows SDK，可通过 VS Installer 的“使用 C++ 的桌面开发”安装。

## 构建安装包

在仓库根目录执行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Build.ps1
```

脚本通过 `vswhere` 查找 VS 2026，准备官方 `Microsoft.VSSDK.BuildTools` 18.12.1606，编译菜单、运行组件和扩展后打包。需要手动选择 VS 时可传入 `-VisualStudioRoot "<VS 2026 安装目录>"`。

主要输出位于被忽略的 `out/`：

- `out/extension/CLearn.CurrentFile.vsix`：Release 安装包。
- `out/extension/CLearn.CurrentFile.vsix.sha256`：安装包校验和。
- `out/tooling/`：本地打包工具缓存。

构建脚本不安装扩展或修改 VS 设置。安装时先关闭目标 VS，再打开生成的 VSIX；保持原扩展升级身份，不并排安装拦截相同命令的副本。

## 离线工具包

从 NuGet 官方源取得同版本的 `Microsoft.VSSDK.BuildTools` nupkg 后执行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Build.ps1 -BuildToolsPackage "<nupkg 文件路径>"
```

已有完整工具缓存时会复用缓存。不要将工具包、解压缓存或构建产物提交到 Git。

## 其他构建说明

`VS-CurrentFile.slnx` 可用于浏览源码。`scripts/Build-Debug.ps1` 生成独立的 `out/debug/` 调试产物，不能代替公开 Release 安装包。

找不到 VS 时确认主版本为 18；缺少引用程序集时安装 .NET Framework 4.8 开发引用程序集。工具缓存不完整时仅处理报错指出的缓存项，不清空源码或用户状态。路径过深时使用较短的仓库目录。
