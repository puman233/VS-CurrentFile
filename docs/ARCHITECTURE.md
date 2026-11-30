# 1.2.2 架构

`CurrentFilePackage` 在 VS 的解决方案、文件夹或 C/C++ 文档上下文加载。设计模式、当前文件模式且活动文档为 `.c/.cpp` 时，拦截标准 F5/Ctrl+F5 命令；其他情形透传。模式按完整解决方案路径或 Open Folder 工作区路径保存在用户设置中。

启动命令同步捕获 Document 对象、配置和运行方式，设置单实例构建忙状态。修改过的文档通过 RDT 查找捕获的文档数据，调用 `IVsPersistDocData.SaveDocData(VSSAVE_Save)` 保留原生保存提示；取消时阻止构建和启动，Save As 后使用该 Document 的实际路径。构建期间换标签不重新查找活动文档。

扩展调用安装目录的 `VSCurrentFile.Build.exe build --source <绝对路径> --configuration Debug|Release --vs <VS根目录> --result <Requests中的结果路径>`。运行时使用系统 LocalApplicationData；测试可显式通过 `--state` 隔离状态目录。

构建组件只将受信任的 VS 安装路径传给 `VsDevCmd.bat` 导入 x64 工具链环境。用户源码路径通过 Windows argv 转义后直接传给 cl.exe，不进入 shell 或响应文件。编译当前源文件和自带控制台 UTF-8 初始化单元，然后显式链接；不读取工作区脚本、CMake 或项目编译属性。

成功结果含 `success/source/configuration/executable/workingDirectory/manifest`；失败结果无可启动 executable。请求、源码、缓存范围与现存 exe 均核对后，扩展使用 NativeOnly 调试引擎及 IntegratedConsole 启动，禁止失败后回退到历史产物。

每次构建生成独立运行目录，保留 obj/pdb；不同来源、配置、工具版本和运行不会复用 exe。`run.json` 保存身份和 building/ready/running/exited/cleaned/failed 状态，`run.lock` 保护构建与清理元数据。

启动返回的 PID 和创建时间交给独立 watch 进程。身份匹配后等待退出，再删除本次 exe；watch 不依赖 VS 继续运行。退出后的文件占用有限重试，后续 sweep 重试遗留项。不能确认进程身份时不删除。显式缓存清理仅删除已完成目录中的已知构建文件，拒绝缓存外路径和链接目录，不递归删除未知文件。

菜单 CTO 必须嵌入 managed resource table，资源名为 `_EmptyResource.resources`，其中 `Menus.ctmenu` 键保存 `byte[]`，并以该键注册。选项页采用 DialogPage，在 VS 2026 新设置界面通过兼容链接打开。快捷键不再重写；发现旧恢复备份时仅复制到用户 Backups。

配置由运行组件中的 SettingsValues、UserSettings、SettingsStore 和 SettingsSession 管理。版本 3 文档保存全局默认及工作区逐项覆盖；旧无版本和版本 2 在备份后迁移；空值表示继承，空参数字符串是明确覆盖。每次启动 Resolve 生成独立快照，UI 草稿不直接引用已启动请求。

SettingsStore 使用基于配置文件位置的跨进程互斥与原子写入。旧版字段迁移时先备份；格式损坏恢复原生模式。I/O 错误或未知更新格式不重写。SettingsSession 只合并修改字段，选项页关闭时丢弃尚未应用的草稿。

构建 CLI 增加可选 --c-standard、--cpp-standard、--working-directory；缺省保持 C17/C++20 和源码目录。扩展先解析工作区目录并核对目录存在，再传给构建组件和调试器；程序参数仅传入调试器 bstrArg，不进入编译请求或日志。--version 无状态输出与 VSIX 对比。

清理逐项验证运行清单，损坏项保留并记为 skipped，不中断有效项。计数只包含实际改变的运行目录，重复空清理返回 0。现有缓存边界、链接和进程身份检查保留。

`legacy/workspace` 和来源哈希仅作迁移参考，不参与通用运行。所有日志只写本地；无遥测或网络运行依赖。

## 编译选项、诊断与工具链接口

`CompilerOptions` 接收结构化目录和宏列表，按源码目录解析相对路径、规范化路径后保序去重，宏按完整定义区分大小写去重。配置界面每行一项，CLI 可重复传入 `--include` 和 `--define`；每个完整 `/I`、`/D` 参数通过 Windows argv 编码传给 cl.exe。用户选项只作用于用户源文件，控制台支持单元独立编译。不接收任意原始编译器/链接器开关。

`Toolchain` 先用受信任的 VS Installer/vswhere 核对 VS 18 安装根，再导入 x64 环境，检查 cl/link、VC 与 SDK 头和库。构建和 `ToolchainHealth.Check` 共用这一路径，避免诊断自检与实际构建使用不同工具链。`doctor --vs ...` 输出 `success/version/compilerVersion/checks` JSON，可选结果仍限制在 Requests；不启动 IDE、安装器或源码程序。

`BuildResult` 兼容原有字段，并增加 `diagnostics` 与 `timings`。诊断含 `severity/code/message/file/line/column`，源码位置从 1 开始，未知为 0；链接二进制来源保留在消息中，不冒充可导航源码。阶段耗时按毫秒记录 `environmentMs/compileMs/linkMs/totalMs`。原始输出仍流向日志接收方，避免在结果 JSON 中重复嵌入整份编译输出。

扩展在主线程把诊断转换为自己的 `ErrorTask`，清理仅针对本扩展上次任务。失败结果也可显示诊断，成功启动仍核对源码、配置、工作目录和缓存路径。带文件和有效行号的条目通过 VS 原生编辑器导航；行列转换有无窗口断言。环境检查菜单异步调用同一 doctor 接口。

设置页使用内部 `Func<SettingsSession>` 工厂：正常运行绑定用户状态和打开时工作区，后台测试注入隔离的真实配置会话。测试直接检查实际 WinForms 控件与 ErrorTask 投影，不显示窗口、不实例化 IDE。宿主菜单、双击导航和视觉/DPI 验收仍需独立 Windows 会话或虚拟机。

MSVC 重定向文本会使用当前 ANSI 代码页（见[微软的 Unicode 输出说明](https://learn.microsoft.com/en-us/cpp/build/reference/unicode-support-in-the-compiler-and-linker)）。cl/link 使用本次进程私有、可继承的匿名管道，通过 `VS_UNICODE_OUTPUT` 接收写句柄；父进程启动子进程后关闭本地写副本，以 UTF-16LE 并发排空管道和普通标准流，再串行派发完整诊断。其他工具不继承外部 Unicode/SARIF 通道；不修改系统或用户控制台代码页，不创建可见控制台。非当前代码页的源码、头文件及链接输出均保留严格路径断言。

## 可靠性与有界诊断

已知配置字段在反序列化前验证原始 JSON 类型，避免隐式转换改变启动参数或清理选项；版本键按大小写不敏感识别，任一未来数值版本在恢复前拒绝覆盖。未知扩展字段与空值继承保持兼容。

`DiagnosticBuffer` 将结构化列表限制为 500 条和 512 KiB UTF-8 序列化预算；消息最多保留 4096 个 UTF-16 码元并避免拆分代理对。容量不足时先淘汰说明再淘汰警告，保留较早的同级条目；结果携带 `diagnosticsOmitted` 与 `diagnosticSummary`，VS 追加无文件信息行。原始编译器输出独立派发且不截断，结果在常规 JSON 长度限制内可交付。诊断定位选择第一个有效文件/位置分隔，消息内的示例诊断不重新解释。

Watch 在读取或改写运行清单前拒绝非正 PID/创建时间；清理无法验证的进程时保留该项并继续其它运行。Store.Write 仅在 finally 清理本次生成的临时文件，不重试或吞掉原保存错误。

两个多行编译设置使用专用 TextBox，声明 ES_WANTRETURN，并在基类处理 WM_GETDLGCODE 后仅为 Return 保留 DLGC_WANTMESSAGE；这避免 TextBoxBase 在 AcceptsTab 为 false 时同时清除回车所需的消息位。其余按键及单行编辑器保持原生行为。后台回归查询真实隐藏 HWND 的 Return、Tab、Escape 消息契约，不替代实际 VS property-page 中的换行、应用和取消验收。
