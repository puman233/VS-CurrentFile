# 架构

## 组件与启动流程

`extension/` 负责 VS 命令路由、编辑器保存、设置页、错误列表及调试器交互；`runtime/VSCurrentFile.Build.exe` 负责编译、工具链发现和退出清理。`legacy/workspace` 不参与当前运行流程。

`CurrentFilePackage` 在解决方案、文件夹或 C/C++ 文档上下文加载。设计模式、当前文件模式且活动文档为 `.c/.cpp` 时拦截 F5/Ctrl+F5；原生项目模式、其他语言及已有调试操作透传给 VS。

启动时同步捕获 Document、工作区和配置快照，并设置单实例构建忙状态。修改过的文档通过 RDT 和 `IVsPersistDocData.SaveDocData(VSSAVE_Save)` 保留原生保存提示；取消时阻止构建，Save As 后使用捕获文档的新路径。构建期间切换标签不会改变目标。

扩展调用安装目录的独立组件：

```text
VSCurrentFile.Build.exe build --source <源码绝对路径> --configuration Debug|Release --vs <VS安装目录> --result <Requests中的结果路径>
```

可选参数包括 `--c-standard`、`--cpp-standard`、`--working-directory` 及可重复的 `--include`、`--define`。缺省使用 C17、C++20 和源码工作目录。`--state` 可指定独立存储根，`--version` 无状态输出组件版本。

成功结果包含 `success/source/configuration/executable/workingDirectory/manifest`；失败结果不提供可启动的 executable。扩展核对请求、源码、配置、工作目录、缓存范围与现存 exe 后，使用 NativeOnly 调试引擎及 IntegratedConsole 启动。程序参数直接传给调试器的 `bstrArg`，不进入编译命令或日志。

## 工具链与编译选项

`Toolchain` 通过受信任的 VS Installer/vswhere 核对 VS 18 安装目录，调用 `VsDevCmd.bat` 导入 x64 环境，查找 cl/link、VC 和 SDK 头文件及库。用户源码和编译选项经 Windows argv 编码后直接传入编译器，不进入 shell、响应文件或工作区脚本。

`CompilerOptions` 按源码目录解析相对包含路径，核对目录存在，规范化后按不区分大小写的完整路径保序去重。宏格式为 `NAME` 或 `NAME=value`，名称使用 ASCII C 标识符，值保留空格和引号；仅精确重复的完整定义去重。每个完整 `/I`、`/D` 参数分别编码，不接受任意原始编译器或链接器开关。

当前源码与控制台 UTF-8 支持单元分别编译，再显式链接。用户包含目录与宏仅用于当前源码，不影响支持单元；项目构建属性和多源码链接不自动继承。

cl/link 使用进程私有、可继承的匿名管道，通过 `VS_UNICODE_OUTPUT` 接收写句柄。父进程启动子进程后关闭本地写副本，以 UTF-16LE 读取 Unicode 管道，同时读取普通标准流，再串行派发诊断。其他工具不继承外部 Unicode/SARIF 通道，不改变系统代码页或创建可见控制台。

`doctor --vs ...` 经 `ToolchainHealth.Check` 调用与构建相同的工具链发现流程，返回 `success/version/compilerVersion/checks` JSON；可选结果文件仍限制在 Requests 内。环境检查不安装组件或启动 IDE、安装器、用户源码程序。

## 设置与界面

`SettingsValues` 表示字段集合，`UserSettings` 保存格式 3 的全局默认和工作区覆盖。工作区按完整解决方案路径或文件夹路径标识；字段为 null 时继承，空字符串明确覆盖。目录列表和宏列表分别按整字段继承或替换，不逐行合并。

旧无版本配置和格式 2 在备份后迁移。已知字段先验证原始 JSON 类型；版本键不区分大小写，任一未来数值版本都拒绝覆盖。损坏格式恢复为原生项目模式；普通 I/O 错误不触发覆盖恢复。

`SettingsStore` 使用基于配置文件位置的跨进程互斥和原子写入。`SettingsSession` 绑定打开时的工作区，持有独立草稿，“应用”只合并修改字段，“取消”丢弃未应用内容。启动快照不随后续设置修改而变化。

工作目录可选源码、工作区或自定义绝对目录；没有工作区时回退到源码目录。自定义目录须存在。包含目录在界面只作语法校验，到构建时再结合源码路径解析和检查。

General 页通过 DialogPage 呈现。目录和宏的多行编辑器声明 `ES_WANTRETURN`，在 `WM_GETDLGCODE` 的 Return 路径保留 `DLGC_WANTMESSAGE`；Tab、Escape 和单行项保持原生处理。

菜单 CTO 嵌入 managed resource table，资源名为 `_EmptyResource.resources`，其中 `Menus.ctmenu` 保存 `byte[]` 并按该键注册。内部身份用于兼容升级，不随显示名称改变。

## 诊断与输出

`BuildResult` 提供 `diagnostics` 与 `timings`。诊断字段为 `severity/code/message/file/line/column`，源码位置从 1 开始、未知为 0；链接器的二进制来源保留在消息中，不作为可导航源码。定位解析采用第一个有效文件/位置分隔，消息中的示例位置不重新解释。

`DiagnosticBuffer` 将结构化列表限制为 500 条、512 KiB UTF-8 序列化预算，单条消息最多 4096 个 UTF-16 码元且不拆分代理对。容量不足时先淘汰说明，再淘汰警告；结果通过 `diagnosticsOmitted` 和 `diagnosticSummary` 表示省略。原始编译输出另行派发，不截断或重复嵌入结果 JSON。

阶段耗时以毫秒记录 `environmentMs/compileMs/linkMs/totalMs`。扩展在主线程将诊断转换为自己的 `ErrorTask`，只替换本扩展上次的任务；带文件和有效行号的条目可通过 VS 编辑器导航。

## 运行清单与清理

状态默认位于 `%LOCALAPPDATA%/VS-CurrentFile`：Cache 保存逐次构建产物和运行清单，Requests 保存请求结果，Backups 保存配置原件。日志只写本地，不发送遥测。

每次构建使用独立目录，不复用历史 exe。`run.json` 保存身份及 building/ready/running/exited/cleaned/failed 状态，`run.lock` 保护元数据。

独立 watch 进程使用 PID 和创建时间确认目标身份，等待退出后删除本次 exe；它不依赖 VS 持续运行。非正身份会被拒绝；活动进程的身份无法确认时不删除。文件占用时有限重试，后续 sweep 可继续处理遗留项。

手动清理只处理完成运行的已知文件，跳过活动及待启动产物；拒绝缓存外路径、链接目录和不匹配的清单。单项损坏或进程不可查询时保留该项，继续处理其他运行；计数只包含实际改变的目录。

`Store.Write` 失败时只清理本次生成的临时文件，保留原始保存错误，不以重试或吞错改变保存语义。
