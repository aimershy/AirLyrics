# AirLyrics 轻词

Windows 版 Apple Music 桌面歌词。歌词浮在其他窗口上方，鼠标移入时显示工具栏。支持逐字高亮、双行翻译、点击穿透和逐曲校准。

**[下载 Windows x64 便携版 1.3.0](https://github.com/aimershy/AirLyrics/raw/refs/heads/main/downloads/AirLyrics-1.3.0-win-x64.zip)**　·　[使用说明](使用说明.md)　·　[查看源码](src)

![轻词的双行模式和悬浮工具栏](docs/lyrics.png)

## 开始使用

1. 使用 64 位 Windows 10 或 11，安装 Microsoft Store 版 Apple Music。程序基于 .NET Framework 4.8，已在 Windows 11 x64 上测试。
2. 将下载的 ZIP 解压到固定文件夹。打开 Apple Music 开始播放，双击 `AirLyrics.exe`。
3. 右键歌词或系统托盘图标打开菜单。拖动歌词调整位置，滚动鼠标滚轮调整字号，双击锁定。单击托盘图标即可解锁。

想随 Apple Music 启动时，在解压目录打开 PowerShell，运行一次 `.\Follow.ps1` 注册当前用户的启动任务。移除任务可运行 `.\Follow.ps1 -Disable`。启动联动依赖系统事件日志。程序没有数字签名，受管理的电脑可能限制运行。

## 右键菜单与字间距

右键歌词、右键托盘图标或点击悬浮工具栏的「···」打开菜单。可直接预览颜色、拖动滑杆调整字号与字距、开关中文翻译和逐字高亮。点击菜单外部或按 Esc 关闭。

<p>
  <img src="docs/menu.png" width="329" alt="浅色菜单与字间距滑杆">
  <img src="docs/menu-dark.png" width="329" alt="Dark menu with character spacing controls">
</p>

**字间距** 可在 0 至 8 之间调节，步进为 0.5，默认 2。点击数值恢复默认，设为 0 使用原始排版。两行歌词按各自字号调整，逐字高亮跟随新的字形位置。含从右到左文本的行保留系统排版。

菜单跟随 Windows 的浅色或深色外观。支持的 Windows 11 系统使用桌面背景模糊。上图为界面预览，实际底色随桌面变化。透明效果关闭或系统不支持时使用实色背景。

## 配色与语言

在「歌词颜色」中悬停预览，点击保存。除了樱花粉、晴空蓝、暖金色和纯白，还可选择这六种渐变。

![鸢尾紫、紫藤粉、薄荷绿、珊瑚橙、玫瑰金、烟雨蓝的歌词效果](docs/palette.png)

**界面语言 / Language**  支持简体中文、繁體中文、English、日本語。切换后，菜单、工具提示和状态文字立即更新。原文和已有中文翻译独立显示。

## 同步与隐私

- 通过 Windows 媒体会话读取播放进度，优先使用手动导入的 LRC、TTML 或 Apple Music 本机缓存。程序不会修改播放器或录制音频。
- 需要补充歌词或核对版本时，默认按歌名和歌手查询 Apple、网易云音乐或 AMLL，并按公开曲目编号获取歌词。专辑和时长只在本机比对。可在右键菜单关闭「联网补充歌词」。
- 有字词时间戳时逐字同步。仅有逐行时间时，按句长估算扫色，长音和停顿可能存在偏差。时间可按每首歌单独微调。
- 本项目不分发歌曲或歌词库。第三方服务、曲库覆盖率及 Apple Music 缓存格式可能变化。

## 从源码构建

安装 Visual Studio Build Tools（Roslyn 编译器，支持 C# 10）和 Windows 10/11 SDK。在项目根目录使用 PowerShell 运行以下命令。

```powershell
.\tests\RunTests.ps1
.\build.ps1
```

默认测试使用合成数据，不访问播放器、歌词缓存或网络。输出为根目录的 `AirLyrics.exe`。如需验证实时联动，先播放音乐，再运行 `.\build\Tests.exe --live`。显式添加 `--online` 才会在测试中使用在线歌词服务。

## 下载校验

`AirLyrics-1.3.0-win-x64.zip` 的 SHA-256 为

```text
d359bb7f30535f356ce7403680dcb50c4b14f4a61edd94b7fa813e85ab9d1f46
```

AirLyrics 是独立项目，与 Apple 无隶属关系。
