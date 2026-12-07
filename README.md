# SAI 2 简体中文补丁

适用于 PaintTool SAI 2 Alpha 2026-12-06 64 位英文原版。补丁涵盖菜单、画布与图层、绘画工具、素材管理、选项、快捷键和提示。

## 使用

1. 完整解压英文原包。
2. 双击 `SAI2-ZH-CN-Patch.exe`，选择英文版文件夹。也可以把英文版文件夹拖到补丁 EXE 上。
3. 打开生成的 `sai2-Alpha-20261206-64bit-zh-CN` 文件夹，运行其中的 `sai2.exe`。

中文版和英文版默认共用 SAI 的用户设置。已有的笔刷名称和图层名称按原内容显示。Windows 对话框使用系统语言，部分程序内置文本可能仍显示英文。

## 构建补丁 EXE

在 VS Code 打开此项目，按 `Ctrl+Shift+B` 运行默认任务「构建汉化补丁 EXE」。该任务调用 Windows 的 .NET Framework C# 编译器，将 `src/PatchApp.cs` 和 `patch.json` 打包到项目根目录的 `SAI2-ZH-CN-Patch.exe`。运行 EXE 和重新打包均无需 Python。

## 修改译文与构建

`src/` 中的编号文本文件是可编辑译文。每组第一行是文本编号范围，第二行是用竖线分隔的译文。`~` 保留原文，`\n` 和 `\t` 分别表示换行和制表符。

在项目目录运行以下命令导出可对照的英文文本索引，并重新生成 `patch.json`。构建脚本使用 Python 3.9 或更高版本。

```powershell
python .\src\extract.py "C:\SAI2\sai2.exe" .\strings.tsv
python .\src\build.py "C:\SAI2\sai2.exe"
```

脚本核对原版程序的 SHA-256，并校验译文中的格式占位符。安装脚本会再次校验输入文件及生成的中文版。
