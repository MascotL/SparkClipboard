<div align="center">
  <img src="./assets/logo.png" alt="SparkClipboard Logo" width="120">
</div>
<h1 align="center">SparkClipboard</h1>
<p align="center">
  A lightweight Windows clipboard enhancement tool
</p>
<div align="center">
  <a href="../LICENSE"><img src="https://img.shields.io/badge/License-Apache%202.0-orange" alt="License"></a>
  <a><img src="https://img.shields.io/badge/Platform-Windows-blue" alt="Platform"></a>
  <a><img src="https://img.shields.io/badge/Backend-C%23%20Worker-green" alt="Backend"></a>
  <a><img src="https://img.shields.io/badge/Desktop-Tauri%202-purple" alt="Desktop"></a>
  <a><img src="https://img.shields.io/badge/UI-Vue%203-brightgreen" alt="UI"></a>
</div>

<div align="center">
  <a href="../README.md"><b>简体中文</b></a> | <b>English</b>
</div>



## Introduction

**SparkClipboard** is a Windows clipboard manager built on a three-layer architecture consisting of a C# Worker, Rust/Tauri, and Vue. It automatically records text, rich text, HTML, images, and files. Even **proprietary formats** are preserved in full, helping address the common problem where private formats—such as Word document formatting and Excel cell data—cannot be pasted exactly as they were copied. You can retrieve anything you have copied and restore it completely when pasting back into the original application. The application also includes aggressive write-protection to filter abnormal writes from other programs.

> The project is currently in an early stage of development. Features may be unstable, and feedback and testing are welcome.

## Key Features

- Clipboard history: save and restore text, HTML, RTF, images, files, and proprietary formats
- Real-time synchronization: event-driven Worker updates keep the frontend cache up to date
- Keyboard navigation: use the non-activating panel and global hook to select items with arrow keys, Tab, or Enter
- Focus preservation: browsing does not steal focus, and the paste target is determined in real time
- Full-text search: quickly search clipboard history with SQLite FTS
- Source application tracking: record the application where content was copied, with configurable exclusions
- System tray resident mode: invoke the app with a hotkey and use the lightweight panel

## Screenshots

| Clipboard | Clipboard - Emoji | Clipboard - Symbols |
| --- | --- | --- |
| ![screenshot_001](./assets/screenshot_001.png) | ![screenshot_002](./assets/screenshot_002.png) | ![screenshot_003](./assets/screenshot_003.png) |

## License

This project is open source under the [Apache License 2.0](../LICENSE).
