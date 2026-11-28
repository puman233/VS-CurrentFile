# 1.1.0 架构

`CurrentFilePackage` 在 VS 的解决方案、文件夹或 C/C++ 文档上下文加载。设计模式、当前文件模式且活动文档为 `.c/.cpp` 时，拦截标准 F5/Ctrl+F5 命令；其他情形透传。模式按完整解决方案路径或 Open Folder 工作区路径保存在用户设置中。

启动命令同步捕获 Document 对象、配置和运行方式，设置单实例构建忙状态。保存取消时阻止启动；Save As 后使用该 Document 的实际路径。构建期间换标签不重新查找活动文档。

扩展调用安装目录的 `VSCurrentFile.Build.exe build --source <绝对路径> --configuration Debug|Release --vs <VS根目录> --result <Requests中的结果路径>`。运行时使用系统 LocalApplicationData；测试可显式通过 `--state` 隔离状态目录。

构建组件只将受信任的 VS 安装路径传给 `VsDevCmd.bat` 导入 x64 工具链环境。用户源码路径通过 Windows argv 转义后直接传给 cl.exe，不进入 shell 或响应文件。编译当前源文件和自带控制台 UTF-8 初始化单元，然后显式链接；不读取工作区脚本、CMake 或项目编译属性。

成功结果含 `success/source/configuration/executable/workingDirectory/manifest`；失败结果无可启动 executable。请求、源码、缓存范围与现存 exe 均核对后，扩展使用 NativeOnly 调试引擎及 IntegratedConsole 启动，禁止失败后回退到历史产物。

每次构建生成独立运行目录，保留 obj/pdb；不同来源、配置、工具版本和运行不会复用 exe。`run.json` 保存身份和 building/ready/running/exited/cleaned/failed 状态，`run.lock` 保护构建与清理元数据。

启动返回的 PID 和创建时间交给独立 watch 进程。身份匹配后等待退出，再删除本次 exe；watch 不依赖 VS 继续运行。退出后的文件占用有限重试，后续 sweep 重试遗留项。不能确认进程身份时不删除。显式缓存清理仅删除已完成目录中的已知构建文件，拒绝缓存外路径和链接目录，不递归删除未知文件。

菜单 CTO 必须嵌入 managed resource table，资源名为 `_EmptyResource.resources`，其中 `Menus.ctmenu` 键保存 `byte[]`，并以该键注册。选项页采用 DialogPage，在 VS 2026 新设置界面通过兼容链接打开。快捷键不再重写；发现旧恢复备份时仅复制到用户 Backups。

`legacy/workspace` 和来源哈希仅作迁移参考，不参与通用运行。所有日志只写本地；无遥测或网络运行依赖。
