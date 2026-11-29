# 从源码构建

本页供需要安装源码版本的使用者和贡献者共同使用。开发协作与扩展调试见[贡献指南](../CONTRIBUTING.md)。

## 环境

| 用途 | 需要 |
| --- | --- |
| 运行扩展 | Windows x64、VS 2026、MSVC x64、Windows SDK |
| 构建 VSIX | VS 2026 的 x64 MSBuild、.NET Framework 4.8 开发引用程序集；首次准备工具需联网或提供离线包 |
| 自动检查 | Python 3.10+；配置和通用集成测试使用 MSVC；旧适配器回归额外需要 VS CMake/Ninja |
| 源码与历史检查 | Git；密钥检查使用 Gitleaks 8.30.1 |

运行依赖在 VS Installer 的“使用 C++ 的桌面开发”中安装。仅构建本项目不要求完整 VSSDK 工作负载；需要的官方打包工具由脚本准备。脚本不安装系统组件、扩展或改变快捷键。

## 在线构建

在 PowerShell 中执行：

```powershell
git clone https://github.com/puman233/VS-CurrentFile.git
cd VS-CurrentFile
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Build.ps1
```

脚本用 `vswhere` 选择 VS 2026，下载 NuGet 官方 `Microsoft.VSSDK.BuildTools` **18.12.1606**，编译菜单、运行组件和扩展，并用官方工具打包。可指定 `-VisualStudioRoot "$env:VSINSTALLDIR"`，前提是此变量确实指向 VS 2026。

生成文件均位于被忽略的 `out/`：

- `out/extension/CLearn.CurrentFile.vsix`：Release 安装包。
- `out/extension/CLearn.CurrentFile.vsix.sha256`：该安装包的 SHA-256。
- `out/tooling/`：本地工具缓存。

关闭目标 VS 后，手动安装 VSIX。显示名称为 VS Current File；不并排安装旧身份的副本。候选版本安装前应先阅读[验证状态](VALIDATION.md)。

## 离线构建

先在可联网环境取得来自 NuGet 官方源的同版本 nupkg，复制到目标仓库的 `out/tooling/vssdk-buildtools.nupkg`，再执行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Build.ps1 -BuildToolsPackage ./out/tooling/vssdk-buildtools.nupkg
```

工具缓存已准备时复用缓存，不重新下载。不要将 nupkg 或解压工具提交到 Git。

## 检查

```powershell
python tests/Test-Repository.py --package
python tests/Test-Runtime.py
python tests/Test-Configuration.py
python tests/Test-CompilerOptions.py
python tests/Test-Diagnostics.py
python tests/Test-DiagnosticVolume.py
python tests/Test-Options.py
python tests/Test-Universal.py
python tests/Test-Standalone.py
git diff --check
```

仓库检查可不带 `--package` 仅检查源码。运行组件回归检查真实 .NET 配置与清理接口；配置集成检查真实 MSVC 标准及 Windows 进程参数，不替代 VS GUI 验收。结果位于 `out/` 下各测试目录，不上传原始用户诊断。

## 常见构建问题

- 找不到 VS：检查安装的是主版本 18，或显式提供安装目录。
- 缺少 .NET Framework 引用程序集：安装 4.8 开发引用程序集；只有运行时不足以编译扩展。
- 缺少 MSVC、SDK 或 CMake：通过 VS Installer 补齐相应组件；CMake 仅是旧版回归依赖。
- 离线工具包不存在：确认路径、版本及官方来源。出现不完整工具目录时，只核实并处理报错指出的 `out/tooling` 项，不清空源码或用户状态。
- 路径过深：换用较短的仓库目录；当前 .NET Framework 组件仍有路径长度限制。

`VS-CurrentFile.slnx` 用于查看源码；可复现 Release 打包以本页脚本为准。Debug 调试包的用途及隔离要求见[贡献指南](../CONTRIBUTING.md)。
