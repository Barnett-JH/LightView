[Windows x64 便携包 · Portable ZIP](https://github.com/Barnett-JH/LightView/releases/download/v0.6.0-preview/LightView-0.6.0-win-x64.zip) · [源码 · Source](https://github.com/Barnett-JH/LightView/releases/download/v0.6.0-preview/LightView-0.6.0-source.zip) · [SHA256](https://github.com/Barnett-JH/LightView/releases/download/v0.6.0-preview/LightView-0.6.0-SHA256.txt)

**简体中文** | [English](https://github.com/Barnett-JH/LightView/blob/main/docs/release-notes/v0.6.0-preview.en.md)

光影 V0.6.0 是首个面向 Windows x64 的公开预览版。它集成快速看图、多标签窗口、瀑布流图片库、文件夹收藏，以及主界面快捷编辑。

### 本版更新

- 「设置 → 常规」和「关于」可查看随包使用说明。首次设置向导链接到光影发布说明。
- 「关于」保留 ImageGlass Classic 来源与许可证入口。项目首页增加功能截图、构建说明和反馈入口。
- 点击深色或浅色摘要、主题卡片或缩略图即可即时预览。点「应用」保存，点「取消」恢复。
- 两张内置主题卡片使用光影界面截图。浅色模式下，顶部标签栏按钮继续使用适合深色底栏的配色。

### 下载与运行

| 文件 | 用途 |
| --- | --- |
| `LightView-0.6.0-win-x64.zip` | Windows x64 便携包，包含 .NET 运行时 |
| `LightView-0.6.0-source.zip` | 本版对应源码、资源和构建脚本 |
| `LightView-0.6.0-SHA256.txt` | 上述两个压缩包的 SHA256 校验值 |

完整解压便携包并运行 `LightView.exe`。保留同目录下的 DLL、资源文件夹和 `.lvportable`。程序尚未签名。

首次启动默认使用简体中文。按 `Ctrl + ,` 打开设置，在「语言」中选择显示语言，点「应用」保存。

在 PowerShell 中执行以下命令，可将输出与校验文件核对。

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath ./LightView-0.6.0-win-x64.zip
Get-FileHash -Algorithm SHA256 -LiteralPath ./LightView-0.6.0-source.zip
```

### 预览范围

预览版覆盖常用静态图片格式和核心查看、标注流程。HEIC、相机 RAW、HDR、动画播放、打印及第三方插件有待系统验证。反馈时请附上 Windows 版本、光影版本和复现步骤。[提交问题](https://github.com/Barnett-JH/LightView/issues)

光影基于 ImageGlass Classic 修改，按 GPLv3 分发。版权、许可和修改记录随发行包提供。[中文项目首页](https://github.com/Barnett-JH/LightView)
