# ANKER 0.5.1-win.32

## 本次更新

- 主窗口收进托盘、最小化或 Windows 锁屏后，暂停主界面的 3D 动画、曲线和数字刷新，并请求挂起 WebView2，以降低后台 CPU 和 GPU 占用。
- 后台功率采集、最近五分钟的历史记录和桌面组件继续运行。重新打开主窗口后，界面立即读取最新数据。

适用于 Windows 10 build 19041 及以上版本和 Windows 11 x64。升级前请从系统托盘退出旧版。Setup 内置离线 WebView2 安装程序。使用便携 ZIP 时，请先完整解压，再运行 ANKER.exe。

## Changes

- When the main window is minimized, sent to the tray, or hidden by a Windows session lock, the app pauses its 3D view, charts and animated readouts and requests WebView2 suspension to reduce background CPU and GPU usage.
- Power monitoring, the rolling five-minute history and the desktop widget continue to run. Reopening the main window refreshes it with the latest readings.

Requires x64 Windows 10 build 19041 or later, or Windows 11 x64. Exit the previous version from the system tray before upgrading. Setup includes the offline WebView2 installer. For the portable build, extract the entire ZIP before running ANKER.exe.
