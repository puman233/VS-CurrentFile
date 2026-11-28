# VS Current File

Visual Studio 2026 C/C++ 当前文件运行与调试扩展，当前版本 **1.1.0**。

新建控制台项目、空项目或解决方案，或者打开普通文件夹后，打开一个自带 `main` 的 `.c/.cpp`：

- **F5**：保存、编译并调试当前文件。
- **Ctrl+F5**：保存、编译并运行当前文件。
- **F9** 设置断点，**F10/F11** 单步，**Shift+F5** 停止调试。

同一工程中可以存在多个独立 `main`，启动时只编译当前文件。无需复制脚本、设置启动项目、注释其他入口或添加 CMake 配置。

程序正常结束后，VS 原生调试控制台保留输出，按任意键关闭。扩展默认在进程结束、文件释放后自动删除该次 exe，保留 obj、pdb 等缓存。VS 的“调试停止时自动关闭控制台”选项应保持关闭，以保留 F5 的结束窗口。

## 当前文件与原生项目模式

默认按当前文件运行。在“工具”菜单使用 **VS Current File 模式切换**命令，或进入“工具 → 选项 → VS Current File → General”切换当前工作区模式。

VS 2026 新设置界面可能先显示 **General** 链接，点击后打开兼容选项对话框。

模式按解决方案路径或打开的文件夹分别记忆；未打开工作区的独立文档使用全局默认。其他语言、调试中的继续和单步仍由 VS 处理。

当前文件模式面向**每个文件自带 main 的独立控制台程序**，可以包含相对路径头文件。多源码链接、第三方库、MFC/Qt、项目自定义宏和预编译头配置等，请切回原生项目模式。切换模式不会修改 `.vcxproj`、CMake 或源码。

## 配置与存储

“General”中可以选择 Debug/Release、设置退出后是否删除 exe、设置新工作区的默认模式，并清理已完成运行的缓存。配置独立于 VS 工具栏的项目配置；默认 **x64 Debug、C17/C++20、UTF-8**。

构建每次重新编译当前文件，因此修改头文件也会生效。构建失败、缺少入口、保存取消时，不运行旧程序；构建中切换标签不会改变已捕获的文档，连续启动不会并发构建。

工具状态统一保存在 `%LOCALAPPDATA%/VS-CurrentFile`：

- `Cache/`：按工具版本、源码绝对路径摘要、配置和本次运行身份隔离的产物。
- `Requests/`：本地构建结果。
- `settings.json`：用户配置和各工作区模式。
- `launch-events.jsonl`：本地构建、启动和清理记录。
- `Backups/`：发现旧学习目录的快捷键恢复备份时，保留一份副本。

扩展不向源码目录写构建文件。VS 自身的 `.vs` 缓存、原生项目模式生成的文件和历史 exe 不由此功能自动清理。文件读写练习的工作目录是源码所在目录，测试时请使用数据副本。

程序运行时 exe 不删除；文件暂时被占用时延迟重试，后续启动再处理。清理只接受本工具的运行清单和缓存内路径。手动清理跳过正在运行、正在构建及等待启动的产物；少量清单和锁文件保留用于身份校验。

## 构建、安装与卸载

需要 Windows、Visual Studio 2026、MSBuild 和 .NET Framework 4.8 开发引用程序集；运行 C/C++ 还需要安装“使用 C++ 的桌面开发”中的 MSVC x64。通用运行不依赖 CMake、Ninja、Python或学习仓库。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Build.ps1
```

脚本自动通过 `vswhere` 查找 VS 2026，也可传 `-VisualStudioRoot "你的 VS 安装目录"`。首次构建下载微软官方 `Microsoft.VSSDK.BuildTools` 18.12.1606；离线可传 `-BuildToolsPackage "该版本的 nupkg 路径"`。

安装包：`out/extension/CLearn.CurrentFile.vsix`。关闭 VS 后安装到当前用户实例。显示名称为 **VS Current File**；内部 `CLearn` 名称与扩展身份保留以升级原有安装，不能再并排安装旧版。

源码可通过 `VS-CurrentFile.slnx` 阅读；打包使用上述脚本。源码、构建组件、菜单资源均随独立项目维护。

卸载：在 VS“扩展 → 管理扩展”找到 VS Current File，卸载并重启。用户状态目录及原学习目录的恢复备份保留；升级和卸载均不再次覆盖全局键位。

## 测试与项目结构

```powershell
python tests/Test-Universal.py
python tests/Test-Standalone.py
```

第一项覆盖通用构建与进程清理，第二项保留旧工作区适配器回归（第二项需要 VS CMake/Ninja）。自动测试需要 Python 3；实际 VS 验收与测试边界见 [docs/VALIDATION.md](docs/VALIDATION.md)。

- `extension/`：VS 命令路由、选项界面、注册与打包。
- `runtime/`：随 VSIX 安装的独立 MSVC 构建与退出清理组件。
- `scripts/`、`tests/`：构建入口和集成测试。
- `legacy/workspace/`：旧版适配器的隔离迁移参考，通用运行不使用它。
- `docs/`：架构、来源和验证记录。

仓库：[puman233/VS-CurrentFile](https://github.com/puman233/VS-CurrentFile)。配套学习目录已完成精简；本轮按用户明确要求提交并推送源码，未发布 Release。
