# 当前架构与替换边界

这是 1.0.5 的独立开发基线，不代表通用版已经实现。

`CurrentFilePackage` 注册 VS 命令路由，在 Design 模式捕获当前文档和 F5/Ctrl+F5。它沿父目录寻找工作区标记，保存文档后调用工作区 `Build-CurrentExercise.ps1`，消费结果 JSON，成功才调用 `IVsDebugger4.LaunchDebugTargets4`。启动携带 `DBGLAUNCH_IntegratedConsole`，让 VS 控制台在程序结束后保留输出。

旧构建适配器导入当前 VS 的 x64 编译环境，配置 Ninja/CMake，按源码查找独立目标并只构建该目标。成功 JSON 含 `success/source/target/preset/executable/workingDirectory`；失败无可启动 exe。日志和请求保存在工作区 out 下。

`legacy/workspace` 保存该适配器和必要 CMake 文件，不携带学习源码、运行日志、用户绑定或数据。测试复制它到一次性工作区，放入自建练习文件，再调用真实构建入口。

后续替换顺序：先实现随 VSIX 安装、无工作区文件依赖的构建组件及回归，再改命令路由与用户设置，最后接入进程退出后的安全清理。原生调试启动和参数转义逻辑应保留。通用版验证通过前，不删除旧学习工作区配置。
