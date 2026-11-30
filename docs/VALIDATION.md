# 测试与验收

本页定义可重现的测试方法和交付标准。具体执行结果、环境快照、截图及安装日志保存在本地被忽略的 `out/`，不把开发流水写入公共文档。

## 自动检查

在仓库根目录执行：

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

依赖和构建方法见[构建说明](BUILDING.md)。

| 检查 | 验证范围 |
| --- | --- |
| Repository | 源码隐私、Markdown 文件链接、忽略规则、Release 安装包白名单、许可、升级身份及校验和 |
| Runtime | 配置迁移与继承、损坏恢复、交错/跨进程保存、草稿与快照隔离、失败重试和缓存清理 |
| Configuration | 真实 MSVC 语言标准、工作目录及 Windows 参数传输 |
| CompilerOptions | 目录规范化、宏验证与真实 MSVC 包含目录/宏传输（继承迁移由 Runtime 覆盖） |
| Diagnostics | 真实编译/链接诊断、跨代码页源码及头文件位置、原始 Unicode 输出、环境自检及阶段耗时 |
| DiagnosticVolume | 大量真实警告仍交付构建结果、原始输出完整、迟到错误优先、UTF-8 字节预算与代理对截断 |
| Options | 不显示窗口的真实 WinForms 设置绑定、应用与取消；不替代 VS 宿主或视觉验收 |
| Universal | 单文件 C/C++、头文件重建、失败拒绝旧程序、进程身份、运行保护和退出清理 |
| Standalone | 旧适配器的隔离 CMake/Ninja 回归，不参与通用版运行 |

测试使用自建源码和临时状态，不读取用户配置或学习仓库。源码检查可不带 `--package`，并可在非 Windows 环境执行；其他检查使用 Windows 和实际组件。所有结果文件位于各自 `out/` 测试目录，不提交或作为公开诊断上传。

密钥检查同时覆盖完整可达历史和准备提交的源码快照；工作流静态校验不能替代远端 CI 的真实运行。

## VS 图形界面验收

在独立测试环境中检查：

- 安装、旧版升级与配置保留，确认扩展身份及加载版本。
- 空项目、普通文件夹、CMake 工作区及独立文档中的 F5/Ctrl+F5；C/C++ 切换和多个独立入口。
- 断点、变量、单步、停止调试、交互输入及结束后的控制台输出。
- 全局与工作区配置、逐项继承、空参数覆盖、恢复默认、应用与取消、无效目录定位和失败重试。
- 程序启动参数与三种工作目录；修改设置不影响已经开始的构建或运行。
- 保存取消、构建期间切换标签和重复启动；编译错误后不启动旧程序。
- 运行中不删 exe，退出后删除本次 exe，保留 obj/pdb；手动清理跳过活动及待启动产物。
- 主题、键盘导航和缩放下的标签、错误提示及滚动布局。

CLI 的参数传输或配置模块测试不能证明 VS 界面和调试集成已经通过。截图和结果只记录实际完成的场景，不将自动检查结果代写成 GUI 结果。

## 1.2.2 真实 VS 宿主覆盖

1.2.2 在 Visual Studio 2026 中完成以下实际交互验收，结果与后台接口检查分别记录：

- General 页多行目录与宏输入的 Return、Ctrl+Return、Tab 和 Escape；有效设置的应用、取消、工作区继承，以及非法宏阻止保存。
- 保存的头文件搜索目录与宏定义参与当前文件编译。
- 当前 C/C++ 的 F5、断点、局部变量、单步，停止调试及正常退出后的 exe 清理；Ctrl+F5 运行。
- 原生项目模式切换、项目 F5 调试与单步；当前文件编译失败拒绝启动，错误和警告双击导航。

视觉结果限于实际使用的深色主题和显示配置；其它主题、DPI 及所有窗口尺寸组合没有完成覆盖。以上结果也不表示每种工作区类型与设置组合都逐一执行过。后续版本继续按上面的验收清单检查受影响场景。

## 隔离测试入口

优先使用独立账号或虚拟机。开发调试步骤见[贡献指南](../CONTRIBUTING.md)。本项目也提供专用实验 hive 的启动脚本：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Build-Debug.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Start-GuiTest.ps1
```

先完成正常构建。启动脚本创建带独立后缀的 VS hive，只向该 hive 安装 Debug 包，并只在该子进程中设置独立状态目录。会话标记位于 `out/gui-test`，不会重置正常 VS hive。再次启动前须关闭该测试 VS。

状态目录覆盖入口仅编译进 Debug；Release 不包含该环境变量入口。普通实验实例本身不隔离本扩展状态，不能用省略状态隔离的日常 VS 来替代测试环境。调试包含本机符号信息，不得公开分发。

## 交付标准与已知限制

干净源码构建、自动回归、包隐私检查及相应 GUI 验收应全部通过后，再安排正式发布。记录结果时关联源码内容或提交、安装包校验和、实际工具版本和未完成项。

当前 .NET Framework 组件仍有路径长度限制。使用较短的开发和测试目录；不承诺任意长度路径。测试数据使用副本，清理测试不以真实用户数据为目标。

1.2.0 引入错误列表双击、环境检查菜单和新增设置字段；后台接口检查不代写 GUI 结果。1.2.2 实际宿主已覆盖的范围见上，其余组合仍按通用验收清单安排。

1.2.1 另覆盖错误 JSON 类型、未来数值版本与键大小写保护、无效进程身份、不可查询进程后的逐项清理、保存失败临时文件清理，以及非法设置草稿预览。后台报告不替代原有 VS GUI 验收。

1.2.2 增加多行编译设置的原生键盘契约回归：从真实控件隐藏 HWND 查询 Return 的 WM_GETDLGCODE，检查 Tab、Escape 及单行字段的边界。该检查与上面的真实 General 页验收分别记录；后台 HWND 检查本身不代表宿主交互已通过。
