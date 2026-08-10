<div align="center">
  <img src="./.github/assets/logo.png" alt="SparkClipboard Logo" width="120">
</div>
<h1 align="center">SparkClipboard</h1>
<p align="center">
  轻量的 Windows 剪贴板增强工具
</p>
<div align="center">
  <a href="./LICENSE"><img src="https://img.shields.io/badge/License-Apache%202.0-orange" alt="License"></a>
  <a><img src="https://img.shields.io/badge/Platform-Windows-blue" alt="Platform"></a>
  <a><img src="https://img.shields.io/badge/Backend-C%23%20Worker-green" alt="Backend"></a>
  <a><img src="https://img.shields.io/badge/Desktop-Tauri%202-purple" alt="Desktop"></a>
  <a><img src="https://img.shields.io/badge/UI-Vue%203-brightgreen" alt="UI"></a>
</div>

<div align="center">
  <b>简体中文</b> | <a href="./.github/README.en.md"><b>English</b></a>
</div>





## 简介

**SparkClipboard** 是一款 Windows 的剪贴板管理工具，基于 C# Worker + Rust/Tauri + Vue 三层架构构建。他会自动记录文本、富文本、HTML、图片与文件，即使是**私有格式**，也会得到完整保留（改善了市面上各种剪切板对于如：Word 排版格式、 Excel 单元格 这种私有格式无法原样粘贴的问题），让你随时找回曾经复制过的任何内容，并在原应用中完整恢复粘贴。并且还内置了暴力写入保护，过滤掉其他程序的异常写入。

> 目前项目处于早期开发阶段，各项功能都不稳定，欢迎测试并提出反馈。

## 核心特性

- 剪贴板历史：文本、HTML、RTF、图片、文件，私有格式保存与恢复
- 实时同步：Worker 事件驱动推送，前端热缓存即时更新
- 键盘导航：非激活面板 + 全局 Hook，上下左右/Tab/Enter 快速选择
- 焦点保持：浏览态不抢焦点，粘贴目标实时判定
- 全文搜索：SQLite FTS 快速检索历史内容
- 来源应用：记录复制来源，可配置排除
- 系统托盘常驻：热键唤起、轻量面板

## 应用截图

| 剪切板                                                 | 剪切板-表情                                            | 剪切板-符号                                            |
| ------------------------------------------------------ | ------------------------------------------------------ | ------------------------------------------------------ |
| ![screenshot_001](./.github/assets/screenshot_001.png) | ![screenshot_002](./.github/assets/screenshot_002.png) | ![screenshot_003](./.github/assets/screenshot_003.png) |

## 许可证

本项目基于 [Apache License 2.0](./LICENSE) 开源。
