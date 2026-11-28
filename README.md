# VS-CurrentFile

独立维护的 Visual Studio 2026 C/C++ 当前文件运行与调试扩展。

**当前阶段：独立建项。** 本项目保存已验证的 1.0.5 实现并建立独立构建与回归入口。当前安装包仍使用原来的 `C_Learn` 工作区适配；任意文件夹自动生效、自动删除 exe 等能力尚未实施。完整路线见 [ROADMAP.md](ROADMAP.md)。

## 构建

需要 Windows、Visual Studio 2026、MSBuild、.NET Framework 4.8 开发引用程序集；运行学习程序还需要 MSVC x64 和 VS CMake/Ninja 工具。当前构建不依赖学习仓库，也不依赖完整 VSSDK 工作负载。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Build.ps1
```

脚本通过 `vswhere` 查找 VS 2026。也可传 `-VisualStudioRoot "你的 VS 安装目录"`。首次构建下载微软官方 `Microsoft.VSSDK.BuildTools` 18.12.1606；离线时传 `-BuildToolsPackage "该版本的 nupkg 路径"`。

安装包位于 `out/extension/CLearn.CurrentFile.vsix`。构建脚本不会安装、关闭 VS 或改变快捷键。全部生成文件在被 Git 忽略的 `out/` 下。

VS 2026 可以打开 `VS-CurrentFile.slnx` 阅读扩展源码。可复现打包入口以以上脚本为准；它会设置本机 VS 程序集引用路径。

## 验证

构建完成后执行（Python 3，且本机安装了 MSVC/CMake/Ninja）：

```powershell
python tests/Test-Standalone.py
```

测试读取本项目安装包，并在 `out/tests` 下创建临时练习工作区；不访问原学习仓库。覆盖 C/C++、中文与特殊字符路径、只修改头文件、语法错误后拒绝旧 exe、互不阻挡的练习和缺少入口。结果写入 `out/tests/results.json`。

## 项目结构

- `extension/`：VSIX 源码、注册信息和打包清单。
- `scripts/`：独立构建入口。
- `tests/`：不依赖学习仓库的集成检查。
- `legacy/workspace/`：1.0.5 使用的旧工作区构建适配器，供回归和后续替换；不包含学习题源码或数据，也不是通用版模板。
- `docs/`：当前架构、来源和验证记录。

## 安装与兼容性

本次建项保留原扩展身份、程序集名称和版本 1.0.5；`CLearn` 相关内部名称是兼容原安装的历史名称。当前已安装的扩展和学习目录未被修改，不需要重新安装同版本包。

当前行为：只处理有 `clearn.current-file.json` 和 CMake 配置的工作区；F5 调试、Ctrl+F5 运行，使用原生调试控制台保留结束输出，构建失败不启动旧程序。仍依赖该工作区的构建适配文件。此限制将在通用化阶段解除。

后续更新安装包时，提升版本并沿用身份进行升级；不要并排安装另一个拦截 F5 的扩展。安装前关闭 VS，卸载通过“扩展 → 管理扩展”。现有快捷键恢复备份仍留在原学习目录，本次不迁移或重设键位。

项目仓库：[puman233/VS-CurrentFile](https://github.com/puman233/VS-CurrentFile)。当前发布独立开发基线源码，扩展市场尚未发布。
