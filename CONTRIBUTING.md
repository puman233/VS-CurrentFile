# 参与开发

欢迎修复问题、改进文档和补充测试。较大的行为变更请先用 Issue 描述具体使用场景；安全漏洞请走[私密报告流程](SECURITY.md)。

## 准备与构建

环境要求、在线／离线构建和常见错误统一见[构建说明](docs/BUILDING.md)。仅阅读或安装扩展不需要学习 PR 流程；本页面向修改代码和文档的贡献者。

## 本地调试扩展

以下安装和调试步骤应在独立测试账号或虚拟机内完成，不替换日常 VS 中的扩展。实验实例只隔离 VS 配置，本扩展仍使用该 Windows 账号的本地状态目录；不能将同账号实验实例当作用户数据沙箱。

1. 在隔离环境的源码根目录执行正常构建，再生成仅供调试的安装包：

   ```powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Build.ps1
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Build-Debug.ps1
   ```

2. 关闭隔离账号的 VS，手动安装 `out/debug/CLearn.CurrentFile.Debug.vsix`，再打开测试 VS。调试包包含本地 PDB 和源码路径，不能发布或代替 Release 交付。
3. 在该隔离环境的开发 VS 中打开 `VS-CurrentFile.slnx`。使用“调试 → 附加到进程”，选择测试 VS 对应的 `devenv.exe`，代码类型选择托管 .NET Framework 4.x。
4. 在 `CurrentFilePackage.ToggleMode` 或 `BuildAndLaunchAsync` 设置断点。在测试 VS 打开已保存的 C/C++ 文件，使用模式切换或 F5 触发扩展，应命中对应源码。
5. 在开发 VS 的模块窗口核对 `CLearn.CurrentFile.dll` 已加载匹配 PDB。源码位置变化时，选择内容一致的本地源码；符号不匹配则重新构建、安装测试包。

需要额外的实验注册表实例时，可在 VS Developer PowerShell 执行 `devenv /RootSuffix Exp`；这不会自动部署本项目的 DLL。如需在本机自动验收，请按[测试说明](docs/VALIDATION.md)使用专用 hive 和 Debug 状态隔离入口。实验实例使用方法见[微软说明](https://learn.microsoft.com/en-us/visualstudio/extensibility/the-experimental-instance)。

Debug 输出位于独立目录，公开打包仍固定读取 Release 输出。GUID、VSIX 身份、程序集名称用于升级兼容，不随显示名称或文档整理而更改。

## 修改与验证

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

仓库检查验证文档链接、个人路径、忽略规则和安装包白名单。通用测试覆盖真实 MSVC 编译与退出清理；旧回归使用临时工作区，不依赖个人学习仓库。文档变更至少执行仓库检查；构建、运行和打包变更执行全部检查。F5、菜单和断点行为仍需实际 VS 人工验收，见[验证记录](docs/VALIDATION.md)。

安装 **8.30.1** 版 [Gitleaks](https://github.com/gitleaks/gitleaks)，核对官方校验和后可执行：

```powershell
gitleaks dir . --redact=100 --no-banner --exit-code=1
gitleaks git . --log-opts="--all" --redact=100 --no-banner --exit-code=1
```

目录扫描包含本地未提交内容，可能较慢；CI 只向扫描器提供准备提交的源码文件。历史扫描必须使用完整历史。不要把含原文的扫描报告上传至 Issues 或 CI 附件；不要为通过检查而整体排除源码目录。

## 提交与 PR

一个分支完成一件事，使用 `fix/`、`feat/`、`docs/` 或 `chore/` 开头的短期分支。

维护者可以克隆本仓库，再创建功能分支。外部贡献者先在 GitHub Fork；将下面的 `YOUR_GITHUB_LOGIN` 替换为自己的公开账号：

```powershell
git clone https://github.com/YOUR_GITHUB_LOGIN/VS-CurrentFile.git
cd VS-CurrentFile
git remote add upstream https://github.com/puman233/VS-CurrentFile.git
git fetch upstream
git switch main
git merge --ff-only upstream/main
git switch -c docs/improve-readme
```

`origin` 指向自己的 Fork，`upstream` 指向本仓库。完成修改后选择本次实际修改的文件进行提交：

```powershell
git status --short
git diff
git add README.md
git diff --cached
git diff --cached --check
git commit -m "docs: clarify setup instructions"
git push -u origin docs/improve-readme
```

`git add` 只列出本次要提交的文件；检查暂存区后再提交。在 GitHub 创建面向 `main` 的 PR，说明问题、变更后的行为和验证结果。检查通过后由维护者合并，通常选择 Squash merge，再删除短期分支。个人维护也使用这一流程，无需长期 `develop` 分支或另一位维护者批准。

使用 GitHub 提供的 noreply 邮箱作为提交邮箱，不将真实邮箱写入项目文档。Issue/PR 请提供脱敏后的最小复现，不附带整个用户状态目录、私有源码或 `.vs`。

依赖与 Actions 更新由独立 PR 处理。构建入口、使用方式或兼容范围改变时同步更新 README、验证说明和变更记录。提交贡献表示你有权将该贡献按项目的 MIT 许可证提供。

## 配置与回归约定

设置页使用绑定到打开时工作区的草稿，“应用”提交字段差异，“取消”不写入。新增设置应同时覆盖全局、工作区继承、旧配置迁移和无效值处理。不要让 UI 直接整份覆盖 settings.json，也不要在测试中读取真实用户状态。

运行组件提供 `--version`，与源码及 VSIX 清单版本核对。真实 MSVC 回归验证语言标准；Windows 进程回归验证参数传输。它们不能证明设置页视觉、VS 调试器启动或安装升级已通过，仍需独立 GUI 验收记录。
