# 维护约定

本仓库维护 Visual Studio 2026 的 C/C++ 当前文件扩展。开始工作前阅读 README、架构说明与 [维护记录](docs/MAINTENANCE.md)，核对 Git 状态和现有修改。

- 保留用户已有改动；修改前在被忽略的 `out/maintenance/` 记录基线和必要备份。存在并发改动时先核对内容。
- 延续 VSIX 与独立构建模块的职责。保持扩展升级身份、失败不启动旧程序、配置快照及运行身份校验。
- 新设置同时检查全局默认、工作区继承、迁移、应用和取消。运行与清理测试使用隔离状态和自建源码。
- 自动清理通过工具的运行清单与缓存路径验证接口进行。目录归档须有明确清单、逐文件哈希和恢复位置。
- 公开文档记录可复现方法和技术决定；个人路径、安装日志、文件清单及执行进度放在 `out/maintenance/`。
- 按调用方授权执行仓库同步与安装；开始下一轮前读取本地 `out/maintenance/STATE.md`。定时执行、正式 Release 和市场发布分别安排。
- 默认采用后台构建、接口测试和 CI。GUI 验收放在独立 Windows 会话或虚拟机；专用 VS hive 仅隔离配置，不隔离桌面。未完成的 GUI 项目如实记录，不在日常桌面启动交互式验收。
- 构建、运行或打包修改执行下列全部检查；文档修改至少执行 Repository 和差异检查。VS 集成另外进行隔离 GUI 验收。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Build.ps1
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

逐文件审查并暂存变更，走短期分支与 PR；核对最新提交的 CI 后合并。安装使用验收过的 Release 包，并保留旧包和配置备份。
