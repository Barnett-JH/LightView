# 光影 LightView

**简体中文** | [English](README.en.md)

光影是一款 Windows x64 图片查看与标注工具，支持快速翻图、多标签浏览、瀑布流图片库和文件夹收藏。

## 下载 V0.6.0 Preview

[下载 Windows x64 便携包](https://github.com/Barnett-JH/LightView/releases/download/v0.6.0-preview/LightView-0.6.0-win-x64.zip) · [发布说明、源码与 SHA256 校验文件](https://github.com/Barnett-JH/LightView/releases/tag/v0.6.0-preview)

完整解压后运行 `LightView.exe`。便携包自带 .NET 运行时，程序尚未签名。首次启动默认使用简体中文，按 `Ctrl + ,` 打开设置，在「语言」中选择显示语言，点「应用」保存。[使用说明](使用说明.md)

## 功能

- **看图**支持相邻图预加载、滚轮缩放、全屏、极简模式和工具栏自动隐藏。
- **浏览**支持多标签页、网格与瀑布流、文件名搜索和文件夹收藏。
- **标注**支持矩形、箭头、画笔、文字、序号、马赛克、裁剪、翻转与 PNG 副本导出。已画标注可以重新选中编辑。
- **外观**支持深色、浅色和跟随系统。点击主题卡片即可预览。

### 瀑布流图片库

![光影的瀑布流图片库，使用项目生成的示例图片](docs/screenshots/masonry.png)

### 快捷编辑

![光影的快捷编辑界面，示例图上添加了箭头和编号](docs/screenshots/editor.png)

## 构建和测试

在 Windows x64 下使用 .NET 11 SDK 与 PowerShell 7。首轮构建会从 NuGet 下载依赖。推荐打开 LightView.slnx，或直接在项目根目录运行以下命令。

~~~powershell
./Build-LightView.ps1
./Build-LightView.ps1 -Smoke
./Build-LightView.ps1 -Benchmark
./Test-Performance.ps1 -AppFolder ./artifacts/Benchmark -Runs 3
~~~

第一条命令在 artifacts/LightView 生成包含运行时、原生 DLL、主题及语言包的便携程序。第二条会生成独立测试版，检查看图、编辑、界面和多种文件格式，并用 120 张横竖混排的测试图验证网格、瀑布流、中文搜索、滚动、收藏和连续切换标签。结果和界面截图在 artifacts/Smoke/smoke 中。测试专用代码只在定义 LIGHTVIEW_SMOKE 时编译。

后两条命令生成带计时代码的独立版本，再用 32 张 3840 × 2160 的合成 JPEG 测试主视图加载、预加载后内存、逐帧切图、连续输入和松键后的原图绘制。测试目录为 artifacts/Benchmark/bench。LIGHTVIEW_BENCH 与 LIGHTVIEW_SMOKE 均不进入常规发行包。测试时请关闭其他 LightView 实例，保持前后台负载相近。

基准还记录创建一万条文件记录的线程分配量、八个标签的进程内存和切换到目标图片绘制完成的平均耗时。文件记录使用合成路径，不计入图片解码。

再次构建可使用 -Destination 指定一个新的空目录。仅在还原过相同依赖的机器上可添加 -NoRestore。打包时须保留隐藏文件 .lvportable，并附本版对应源码。请勿递交个人配置、缓存、日志和本地测试图片。

## 维护说明

- Windows/Main/AnnotationSelection.cs 处理标注点选、拖动和选框绘制。MarkGeometry.cs 负责计算点击范围、控制点和裁剪翻转前后的坐标。MarkupDocument.cs 按原绘制顺序重放修改记录，移动预览使用画布缓冲区。选框不参与复制和导出。

- Windows/Main/FolderWorkspace.cs 管理标签、收藏和快捷键。非活动标签只保留路径和浏览状态。PhotoLibrary 按列检索可视范围，复用缩略图控件，与底部缩略图栏共享缓存。图片解码依赖与 0.4 相同。

- 核心逻辑和 UI 位于 source/ImageGlass.Lib，Windows 启动器位于 source/ImageGlass.Win32。内部项目名保留以便同步上游代码，发布文件名为 LightView.exe。
- 首页与图像加载逻辑在 Windows/Main/MainWindow_View.axaml 及其代码文件中。主题、图标和语言包在 source/__assets/__app 下。
- Windows/Main/ViewModes.cs 管理极简模式、边缘唤出和工具栏收起。编辑控件 EditorSurface 在首次编辑时创建。使用 -Smoke 验证模式切换、画布尺寸、定时隐藏和恢复。测试还会用 Magick.NET 生成 WebP、AVIF 和 JPEG XL 静态样本并在主视图打开。
- 主界面快捷编辑在 Windows/Main/QuickEditor.cs。MarkupDocument.cs 持有当前帧和工作位图，用操作记录实现撤销重做。测试版会核对裁剪和翻转坐标、橡皮擦、马赛克、历史分支、导出和原图保护，并生成 editor.png。
- 版本号在 source/Directory.Build.props 中维护。上游配置格式版本与本项目发行版本分开管理。
- 便携模式使用 .lvportable 和 lightview.json。未启用便携模式时使用本地应用数据下的 LightView 目录。应用实例名为 LIGHTVIEW_APP。
- 发布包不内置上游自动更新。使用上游库时保留其许可与功能限制，今后功能按独立需求实现。
- Windows 便携版使用 `LightView.slnx` 中的项目构建。归档包含发布标签对应的代码、资源与构建脚本。

本次验证使用 .NET SDK 11.0.101。详见 [使用说明](使用说明.md)。

## 开源许可

光影基于 ImageGlass Classic 修改，并按 GPLv3 分发。原作者版权、上游版本和修改记录见 [NOTICE.md](NOTICE.md)，许可全文见 [LICENSE](LICENSE)。
