# VS Current File

在 Visual Studio 2026 中，通过工具栏调试或运行当前 C/C++ 文件，也可使用 **F5** 和 **Ctrl+F5**。适合每个文件都有独立 `main` 的控制台练习，无需为每道题配置启动项目。

## 主要功能

- 工具栏提供“调试当前文件”和“运行当前文件”，可直接启动活动源码。
- 支持解决方案、普通文件夹、CMake 工作区及单独打开的 `.c/.cpp` 文件。
- 默认 x64、UTF-8、C17/C++20，可选择 Debug/Release 和语言标准。
- 使用 VS 原生调试器，支持断点、变量和单步。
- 提供头文件目录、预处理宏、启动参数和工作目录设置，支持工作区继承。
- 编译错误和警告进入错误列表，可双击定位；构建失败或取消保存时不启动旧程序。
- 默认在程序退出后删除本次 exe，也可切回原生项目模式。

## 安装

需要 **Windows x64、Visual Studio 2026（18.x）**，以及“使用 C++ 的桌面开发”中的 **MSVC x64 工具链和 Windows SDK**。不支持 VS 2022。

从 [v1.3.0 Release](https://github.com/puman233/VS-CurrentFile/releases/tag/v1.3.0) 下载：

- [VSCurrentFile.1.3.0.vsix](https://github.com/puman233/VS-CurrentFile/releases/download/v1.3.0/VSCurrentFile.1.3.0.vsix)：扩展安装包。
- [VSCurrentFile.1.3.0.vsix.sha256](https://github.com/puman233/VS-CurrentFile/releases/download/v1.3.0/VSCurrentFile.1.3.0.vsix.sha256)：SHA-256 校验文件。

核对校验和后，关闭 VS，双击 VSIX 安装，再启动 VS。扩展名称为 **VS Current File**，目前通过 GitHub Release 分发。

## 快速开始

1. 打开文件夹或解决方案，创建并保存 `hello.c`：

   ```c
   #include <stdio.h>

   int main(void) {
       puts("Hello, Current File!");
       return 0;
   }
   ```

2. 在 **VS Current File** 工具栏点击 **调试当前文件** 或 **运行当前文件**。工具栏首次加载时显示一次；隐藏后可从“视图 → 工具栏 → VS Current File”恢复。
3. 使用快捷键时，在“工具”菜单启用 **VS Current File：当前文件模式**，再按 **F5** 调试或 **Ctrl+F5** 运行。按 **F9** 设置断点、**F10/F11** 单步、**Shift+F5** 停止调试。
4. 程序在调试控制台输出 `Hello, Current File!`，构建信息显示在“输出 → VS Current File”。

工具栏按钮始终启动当前文件，不受模式开关限制，也不改变模式；两种启动均使用扩展设置中的 Debug/Release 构建配置。

## 必要限制

- 运行当前文件需要已保存的 `.c/.cpp` 文件，并且该文件有独立入口。
- 多源码链接、第三方库、MFC/Qt、预编译头及完整项目配置请使用原生项目模式。
- 扩展设置独立于项目属性和 IntelliSense；文件读写默认以源码目录为工作目录。
- 过深的源码或缓存路径可能超过 Windows/.NET Framework 的路径长度限制，建议使用较短目录。

## 文档入口

- [使用说明](docs/USAGE.md)：模式、设置、缓存、升级卸载与常见问题。
- [构建说明](docs/BUILDING.md)：从源码构建。
- [变更记录](CHANGELOG.md) · [1.3.0 版本说明](docs/releases/v1.3.0.md)

问题反馈请使用 [Issues](https://github.com/puman233/VS-CurrentFile/issues)，安全问题见[安全说明](SECURITY.md)。

## 许可

本项目采用 [MIT 许可证](LICENSE)。外部工具的许可见[第三方说明](THIRD_PARTY_NOTICES.md)。
