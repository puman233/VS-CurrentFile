# VS Current File

在 Visual Studio 2026 中，用 **F5** 调试、用 **Ctrl+F5** 运行当前 C/C++ 文件。适合每个文件都有独立 `main` 的控制台练习，无需为每道题配置启动项目。可从 [v1.2.2 Release](https://github.com/puman233/VS-CurrentFile/releases/tag/v1.2.2) 直接下载 VSIX 和 SHA-256 校验文件；核对下载后，关闭 VS 并双击 VSIX 安装。

当前版本：**1.2.2**。项目处于早期维护阶段。功能验收范围与方法见[测试说明](docs/VALIDATION.md)。

## 功能与边界

- 支持解决方案、普通文件夹、CMake 工程和单独打开的已保存 `.c/.cpp` 文件。
- 同一工程可以包含多个独立 `main`；当前文件模式只编译活动文件及扩展自带的控制台支持单元。
- 默认 x64 Debug、C17/C++20、UTF-8；可选择构建配置和语言标准。每次启动重新编译，已保存的头文件修改也会生效。
- 构建失败、缺少入口或保存取消时，不启动旧程序。
- 编译错误和警告进入 VS 错误列表，可定位文件、行和列；保留原始输出与各阶段耗时。
- 支持按工作区继承的头文件搜索目录与预处理宏；工具菜单提供运行环境检查。
- 使用 VS 原生调试器，支持断点和单步；默认在目标进程结束、文件释放后删除本次 exe。

可包含相对路径头文件。**多源码链接、第三方库、MFC/Qt、自定义项目宏和预编译头**请切回原生项目模式；扩展不会继承项目的完整构建配置。其他语言和正在进行的调试操作仍由 VS 处理。

## 环境要求与安装

运行扩展需要 Windows x64、Visual Studio 2026，以及“使用 C++ 的桌面开发”中的 MSVC x64 工具链。支持的 VS 主版本为 18，不支持 VS 2022。

常规使用不需要 Python、CMake 或 Ninja。从源码构建需要的 MSBuild、.NET Framework 开发引用程序集、完整命令及离线方法统一放在[构建说明](docs/BUILDING.md)。

需要从源码构建时，在克隆后的仓库根目录执行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Build.ps1
```

脚本通过 `vswhere` 查找 VS 2026，首次构建从 NuGet 下载固定版本的微软官方 `Microsoft.VSSDK.BuildTools`。

自行构建的安装包生成在 `out/extension/CLearn.CurrentFile.vsix`。关闭目标 VS 实例后安装，再启动 VS。构建脚本只生成安装包，不执行安装。

显示名称为 **VS Current File**。内部 `CLearn` 名称及扩展身份用于兼容升级，请勿同时安装另一个拦截相同快捷键的旧版扩展。当前没有扩展市场下载入口。

## 快速开始

1. 打开一个文件夹或解决方案，创建并保存带有 `main` 的 `.c` 或 `.cpp` 文件。例如将以下内容保存为 `hello.c`：

   ```c
   #include <stdio.h>

   int main(void) {
       puts("Hello, Current File!");
       return 0;
   }
   ```

2. 在“工具”菜单确认 **VS Current File：当前文件模式**。也可进入“工具 → 选项 → VS Current File → General”。VS 新设置界面可能先显示兼容设置链接。
3. 按 **F5** 调试，或按 **Ctrl+F5** 运行。使用 **F9** 设置断点、**F10/F11** 单步、**Shift+F5** 停止调试。
4. 在 VS Current File 输出窗格查看构建信息，在原生调试控制台查看程序输出。要保留结束后的控制台，请关闭 VS 的“调试停止时自动关闭控制台”选项。

示例的预期输出为 `Hello, Current File!`。

文件读写程序默认以源码目录作为工作目录，可在设置页更改。程序自身可能修改工作目录中的数据；练习时请使用数据副本。

已知限制：过深的路径可能触发 Windows/.NET Framework 路径长度限制。开发和回归测试建议使用较短的仓库目录；当前不承诺支持任意长度的源码或缓存路径。

## 模式、缓存与隐私

在 General 页选择编辑“全局默认”或“当前工作区”。工作区设置按解决方案路径或文件夹分别保存，每一项可选择“继承全局”；独立文档使用全局设置。界面会显示有效值。

| 设置 | 可选值 | 默认值 |
| --- | --- | --- |
| 运行模式 | 当前文件、原生项目 | 当前文件 |
| 构建配置 | Debug、Release | Debug |
| C 标准 | C11、C17 | C17 |
| C++ 标准 | C++14、C++17、C++20 | C++20 |
| 头文件搜索目录 | 每行一个目录；相对路径基于源码目录 | 空 |
| 预处理宏 | 每行一个 `NAME` 或 `NAME=value` | 空 |
| 程序启动参数 | Windows 参数文本，如 `--name "中文 空格"` | 空 |
| 工作目录 | 源码目录、工作区目录、自定义绝对目录 | 源码目录 |
| 退出后删除 exe | 开启、关闭 | 开启 |

点击“应用”或“确定”保存，点击“取消”放弃尚未应用的草稿。切换编辑范围保留两边的草稿；恢复默认／继承也需要应用才保存。设置在下一次启动生效，不改变当前构建或运行。工作区的空参数可以覆盖非空全局参数。

目录列表和宏列表分别按整字段继承或覆盖，不与全局逐行合并；工作区空文本可覆盖非空全局值。目录每行填写一项，无需额外包裹引号；相对目录始终相对于当前源码所在目录，重名目录在规范化后去重。宏名称使用 ASCII C 标识符，例如 `FEATURE_ENABLED`、`ANSWER=42`、`GREETING="hello world"`。这些选项只作用于用户源文件，扩展的控制台支持单元独立编译。多源码链接、库链接和完整项目配置仍使用原生项目模式。

这些设置仅用于扩展的当前文件模式，独立于 VS 工具栏的项目配置和 IntelliSense 设置。原生项目模式使用项目自己的编译与启动配置。选择“工作区目录”但没有工作区时使用源码目录；自定义目录须已存在。启动参数直接交给调试器，不作为 shell 命令执行。

扩展状态保存在 `%LOCALAPPDATA%/VS-CurrentFile`，不向源码目录写构建产物：

| 内容 | 用途 |
| --- | --- |
| `Cache/` | 隔离各次构建的 exe、obj、pdb 与运行清单 |
| `Requests/` | 本地构建结果 |
| `settings.json` | 版本化的全局设置及工作区逐项覆盖 |
| `launch-events.jsonl` | 本地启动和清理记录 |
| `Backups/` | 旧配置迁移、损坏配置恢复及旧快捷键备份 |

**日志、构建结果、设置及调试符号可能包含源码或工作区绝对路径。** 提交问题前请删除用户名、个人目录和其他敏感内容，不要上传整个状态目录。扩展运行不发送遥测；构建工具下载需要联网。

自动清理只处理扩展缓存中的本次 exe，保留 obj/pdb；手动清理跳过活动运行及待启动产物。源码目录中的旧 exe、VS 的 `.vs` 缓存及原生项目产物不由扩展清理。

升级自动将旧配置迁移到格式 3 并备份原件，保留原有字段及工作区覆盖。损坏配置恢复为原生项目模式，并在输出／设置页提示；可在菜单重新启用当前文件模式。普通读写失败和来自更新版本的配置不会被自动覆盖。

卸载请在 VS“扩展 → 管理扩展”中操作并重启。卸载不会删除用户状态目录。

## 错误定位与环境检查

构建结果中的 MSVC 错误、警告与说明会加入扩展自己的错误列表；双击有文件位置的条目可导航，链接器等无文件诊断仍可阅读。每次构建只替换本扩展上一次的诊断，不清除项目或其他扩展的错误。输出窗格保留原始诊断，并汇总环境准备、编译、链接及总耗时。错误列表最多显示 500 条，结构化诊断使用 512 KiB UTF-8 预算，超长消息会缩短；超过上限时显示摘要，优先保留错误、再保留警告。完整文本仍在输出窗格中，不因大量警告阻止成功构建的交付。

在“工具”菜单选择 **VS Current File 环境检查…**，可检查当前 VS 的 MSVC x64 与 Windows SDK 准备状态，并查看修复建议。检查在后台运行辅助进程，不显示窗口，不启动 IDE、安装器或用户源码程序。需要自动化接入时，构建组件提供同一检查的 JSON 输出：

```powershell
out/extension/VSCurrentFile.Build.exe doctor --vs "<VS 安装目录>"
```

命令行构建还支持重复的 `--include <目录>` 和 `--define <宏>`；使用 `--help` 查看完整命令。这些参数直接传给编译器，不通过工作区脚本。详细接口见[架构说明](docs/ARCHITECTURE.md)。

## 开发与测试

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
```

请先完成构建。检查需要 Python 3.10+；旧版适配器回归额外需要 VS CMake/Ninja。完整开发步骤见[贡献指南](CONTRIBUTING.md)，测试范围和人工验收边界见[测试说明](docs/VALIDATION.md)。

| 目录 | 内容 |
| --- | --- |
| `extension/` | VS 命令路由、选项和打包清单 |
| `runtime/` | 随 VSIX 安装的构建与退出清理组件 |
| `scripts/`、`tests/` | 构建入口与检查 |
| `docs/` | 架构、验证及维护说明 |
| `legacy/workspace/` | 旧适配器，供隔离回归使用，不参与通用版运行 |

架构决定与后续待办见[维护记录](docs/MAINTENANCE.md)；仓库内的维护约定见 [AGENTS.md](AGENTS.md)。

## 反馈与许可

排查问题时先看“输出 → VS Current File”：

- **未触发扩展：**确认已保存 `.c/.cpp`、已启用当前文件模式、扩展已加载；其他语言及原生项目模式交给 VS 处理。
- **缺少 MSVC：**在 VS Installer 中安装“使用 C++ 的桌面开发”所需的 MSVC x64 和 Windows SDK。
- **配置恢复提示：**到 General 页检查全局和工作区有效模式；需要时重新启用当前文件模式，原配置保留在本地 Backups。
- **目录不存在：**修正当前范围的自定义工作目录，或恢复继承／源码目录。
- **路径过长：**使用较短的开发和测试目录；目前仍有 Windows/.NET Framework 路径长度限制。

普通问题请使用 [Issues](https://github.com/puman233/VS-CurrentFile/issues)；疑似安全漏洞请按[安全说明](SECURITY.md)私密报告。后续安排见[路线图](ROADMAP.md)，版本记录见[变更记录](CHANGELOG.md)。

本项目采用 [MIT 许可证](LICENSE)。VS SDK、MSVC 等外部工具不属于本项目的 MIT 授权范围，见[第三方说明](THIRD_PARTY_NOTICES.md)。
