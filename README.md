# SerialTool 串口工作台

Windows 多串口调试工具，使用 C# 和 Windows Forms 开发。

- 同时监视 1 到 4 路串口，支持日志保存、查找、关键词高亮与 Notepad++ 查看。
- 支持文本、HEX、定时发送和分组指令库，可导入 SSCOM 指令。
- 支持侧边指令库、全页编辑、批量发送和 Windows 显示缩放。

## 运行

从 [Releases](https://github.com/xinjingeng/SerialTool/releases) 下载便携版，解压到可写目录，运行 SerialTool.exe。建议使用 Windows 10/11 和 .NET Framework 4.8。

选择通道、串口号和波特率，点击「打开」。发送前请核对目标通道和指令内容。使用批量发送时可按 Esc 停止后续指令。

## 从源码构建

在 Windows PowerShell 中从仓库根目录执行以下命令。构建脚本使用系统 .NET Framework 64 位 C# 编译器。

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Package.ps1
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\Check.ps1
~~~

构建生成 SerialTool.exe 和 SerialTool-portable.zip。第二条命令运行离线界面与协议测试，无需连接串口。

默认发布包使用内置示例。个人使用时可给 Package.ps1 指定 -DataDir 传入原程序目录，加入指令库、关键词及端口设置。对外发布前请检查压缩包内容，避免分享个人数据。
