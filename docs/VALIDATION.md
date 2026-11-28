# 独立建项验证

日期：2026-11-28。环境：Windows、Visual Studio Professional 2026 18.12、MSVC x64、.NET Framework 4.8、Python 3.13。

## 独立构建

项目位于 `D:/Coding-Tools/VS-CurrentFile`，是单独初始化的本地 Git 仓库。构建脚本自动发现本机 VS 2026，成功编译扩展并用官方 VSSDK 工具打包。

本次首次构建使用已有官方 `Microsoft.VSSDK.BuildTools` 18.12.1606 nupkg 的本地副本，放在本项目 `out/tooling`；构建入口通过 `-BuildToolsPackage` 指向该副本，不从学习目录加载构建文件。联网下载分支本轮未重新测试。

产物：`out/extension/CLearn.CurrentFile.vsix`，36,311 字节。保留原扩展身份和 1.0.5 版本，未安装该同版本包。

## 独立集成检查

`python tests/Test-Standalone.py`：**7 项通过**。

- VSIX 内含官方打包元数据、程序集和注册文件；升级身份及基线版本一致。
- C 文件编译运行，UTF-8 中文、空格及 `&` 路径正确，工作目录为源码目录。
- 仅修改包含的头文件后重建，输出由 1 变为 2。
- 新增同名 C++ 文件能被发现，独立目标不重名。
- 语法错误重建返回失败且不交付旧 exe；另一练习仍可构建运行。
- 缺少 main、源码缺失均失败，不交付可运行路径。
- x64 Release 配置构建与运行成功。

回归在本项目 `out/tests` 中建立一次性工作区，仅使用 `legacy/workspace` 和测试自建源码，不读取或修改原学习目录。机器可读结果见 `out/tests/results.json`。

## 保留与边界

核对原扩展 6 个源码/配置文件的来源哈希，均未改变；独立项目的主扩展代码与原 1.0.5 完全一致。来源记录见 `ORIGIN.json`。

本轮未改变已安装扩展、运行配置或键位，未清理学习文件，也未提交、推送或发布。没有重新做 GUI 调试验收；此前已验证的原生调试和保留控制台行为作为本次未改动的基线。

当前交付为独立开发项目，尚未实现全局当前文件调试、自动删除 exe 或学习目录精简；后续按 `ROADMAP.md` 实施。
