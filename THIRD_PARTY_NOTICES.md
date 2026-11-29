# 第三方说明

本仓库代码按 [MIT](LICENSE) 提供。外部 SDK、编译器及平台组件按各自许可提供，不因项目采用 MIT 而被重新授权。

- 构建使用微软官方 `Microsoft.VSSDK.BuildTools` 18.12.1606，通过 [NuGet](https://www.nuget.org/packages/Microsoft.VSSDK.BuildTools/18.12.1606) 下载；工具包不提交到仓库，也不打入 VSIX。
- 扩展引用本机 Visual Studio SDK 程序集，项目引用设置为不复制；VS、MSVC 和 .NET Framework 由用户单独安装并遵守其许可。
- CI 使用 GitHub Actions 和 Gitleaks，仅作开发检查，不随扩展分发。其源码和许可分别见 [Actions](https://github.com/actions) 与 [Gitleaks](https://github.com/gitleaks/gitleaks)。

旧适配器来源版本和哈希记录在 [ORIGIN.json](docs/ORIGIN.json)，用于追溯，不包含个人来源路径。该记录不替代第三方许可审查。以后引入第三方代码时，先核实许可并保留原有版权和许可文件，再更新本说明。
