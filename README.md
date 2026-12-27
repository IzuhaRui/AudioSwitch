<div align="center">

# 🔊 音频设备切换器（AudioSwitch）

**点一下托盘图标，直接切换音响 / 耳机 / 麦克风——每个设备还能单独调音量。**

[![下载最新版](https://img.shields.io/github/v/release/IzuhaRui/AudioSwitch?style=for-the-badge&label=%E4%B8%8B%E8%BD%BD&color=2ea44f)](https://github.com/IzuhaRui/AudioSwitch/releases/latest)
[![Windows 10](https://img.shields.io/badge/Windows-10-0078D6?style=for-the-badge&logo=windows&logoColor=white)](#系统要求)
[![License](https://img.shields.io/badge/License-MIT-3da639?style=for-the-badge)](LICENSE)

<img src="docs/preview-light.png" width="480" alt="AudioSwitch 界面预览">

<sub>免安装 · 无需管理员权限 · 无需安装 .NET 运行库</sub>

</div>

> **⚡ 一键下载**：[AudioSwitch-1.6.4-win10.zip](https://github.com/IzuhaRui/AudioSwitch/releases/latest/download/AudioSwitch-1.6.4-win10.zip)　解压后双击 `AudioSwitch.exe` 即可使用。

## 它能帮你做什么

Windows 自带的音量面板只能调**当前**设备，换个音响要层层点进「声音设置」。AudioSwitch 把这件事缩成两次点击，并且让每台设备都有**自己的音量**。

| 功能 | 说明 |
| :-- | :-- |
| 🎧 **一键切设备** | 面板列出所有音响、耳机、HDMI、麦克风，单击即切换，面板不会关闭，可以连续切 |
| 🔊 **每设备独立音量** | 每台设备一条音量条 + 静音按钮，调好一次就记住 |
| 📊 **实时电平** | 音量条会随声音跳动，一眼看出哪个设备在出声 |
| 🎚️ **应用单独调音** | 面板底部切到「应用音量」，给每个程序单独调音量、静音 |
| 🌗 **跟随系统** | 自动适配浅色 / 深色任务栏，原生阴影与字体 |
| 🚀 **开机自启** | 右键菜单一键开关，不需要管理员权限 |

## 30 秒上手

1. **下载**：点上面的下载按钮，得到 `AudioSwitch-1.6.4-win10.zip`，解压到固定文件夹（例如 `D:\Tools\AudioSwitch`）。
2. **运行**：双击 `AudioSwitch.exe`。若提示「Windows 已保护你的电脑」，点「更多信息」→「仍要运行」。
3. **找图标**：任务栏右下角会出现一个喇叭图标；没看到就点 **^** 展开隐藏图标，把它拖到任务栏上固定。

> 压缩包里还有两份文字说明：`使用说明.txt`（完整）和 `使用说明-极简版.txt`（一页纸）。

## 日常操作

| 想做什么 | 怎么做 |
| :-- | :-- |
| 打开面板 | **左键单击**托盘图标 |
| 切换设备 | **单击**设备名称（✓ 会移到新设备） |
| 调音量 | 在音量条**任意位置按住拖动**，不用对准圆点 |
| 静音 / 取消静音 | 单击音量条左边的**喇叭图标** |
| 隐藏不用的设备 | **右键**设备名称 →「隐藏此设备」 |
| 恢复隐藏的设备 | 右键托盘图标 →「取消所有隐藏」 |
| 给单个程序调音量 | 面板底部「应用音量」；返回点「返回设备」 |
| 关闭面板 | 再点一次托盘图标 / 按 `Esc` / 点面板以外的位置 |
| 其他设置 | 右键托盘图标（声音设置、开机自启、提示音、切换范围…） |

## 界面

| 浅色 | 深色 |
| :-: | :-: |
| <img src="docs/preview-light.png" width="380" alt="浅色界面"> | <img src="docs/preview-dark.png" width="380" alt="深色界面"> |

| 应用音量页 | 托盘图标 |
| :-: | :-: |
| <img src="docs/preview-apps.png" width="380" alt="应用音量页"> | <img src="docs/tray-icons.png" width="380" alt="托盘图标状态"> |

## 常见问题

| 现象 | 解决办法 |
| :-- | :-- |
| 双击后没反应，托盘也没有图标 | 确认是从文件夹里双击 `AudioSwitch.exe`；若弹出提示框，按提示操作 |
| 任务栏找不到图标 | 点任务栏右下角 **^** 展开隐藏图标，可拖到任务栏固定 |
| 提示「无法创建任务栏通知区域图标」 | 确认 Windows 资源管理器（`explorer.exe`）正在运行，再重新双击 |
| 提示「Windows 已保护你的电脑」 | 程序未签名。点「更多信息」→「仍要运行」 |
| 音量条拖不动 / 是灰的 | 部分虚拟声卡不支持软件音量控制，只能在系统里调 |
| 设备列表比系统里少 | 只显示当前「活动」的设备；蓝牙耳机未连接时不会出现 |
| 开机自启设置失败 | 安全软件可能拦截了注册表写入，放行后重试 |

出问题时可以查看日志：`%LOCALAPPDATA%\AudioSwitch\AudioSwitch.log`。设备切换会在日志中留下
`switch.begin / switch.role.result / switch.readback / switch.end` 记录，包含目标设备、各角色
HRESULT、耗时和回读结果，可用同一个 `switch=` 编号串起一次操作。

## 系统要求

- **Windows 10**（1607 及以上，推荐 1903 / 22H2）
- 不需要安装 .NET：Win10 自带 4.8 运行库即可运行
- 不需要管理员权限

## 更新日志

<details>
<summary><b>最近几个版本</b>（点击展开）</summary>

- **v1.6.5（待发布）** — 默认设备切换移到独立工作线程，每次切换逐角色记录 HRESULT、耗时与回读；
  部分失败会明确提示，驱动迟迟不返回时面板仍可响应。电平采样从 45 ms 调整为 100 ms，静音端点自动
  降到 400 ms，失败端点按 1–30 秒指数退避；应用页失败的会话电平不再每帧重试。托盘新增「切换范围」，
  可选择不改当前通信设备；设备状态变化时只清理对应缓存，通知风暴改为固定上限合并刷新。
- **v1.6.4** — 修复 0% 音量下手动静音后，关闭再打开面板时静音图标 × 丢失。
- **v1.6.3** — 拖动音量条时不再连续响，松开鼠标后只响一次。
- **v1.6.2** — 应用页刷新不再打断正在拖动的手势；新增极简版使用说明。
- **v1.6.1** — 修复应用音量 / 静音设置无效；应用页新增实时电平与应用图标。
- **v1.6.0** — 新增「应用音量」页，可给每个程序单独调音量。

更早的版本见 [Releases](https://github.com/IzuhaRui/AudioSwitch/releases)。

</details>

<details>
<summary><b>开发者文档</b>：从源码构建、目录结构、隐藏命令行参数</summary>

### 构建

需要 Visual Studio 2022（含 MSBuild）和 .NET Framework 4.7.1 目标包，Windows 10 SDK 不是必需的。

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

成品输出在 `dist\`；也可以指定输出目录：`build.ps1 -DistDirectory dist-1.2`。若提示 dist 里的 exe 正在运行，先从托盘菜单退出再编译。

单元测试（20 项纯逻辑、策略与工作线程测试：隐藏设备持久化、图标映射、角色范围、切换结果分类、轮询退避等）：

```powershell
powershell -ExecutionPolicy Bypass -File test.ps1
```

报告输出到 `tests\unit-test-report.txt`，全部通过时进程退出码为 0。

### 目录结构

```
AudioSwitch/
├─ src/
│  ├─ App/      入口、单实例、启动模式、组合根（AppHost）、诊断命令
│  ├─ Audio/    设备与音量服务、Core Audio COM 互操作、设备通知
│  ├─ Platform/ 日志、Win32 封装、权限检测、主题、开机启动
│  ├─ Tray/     托盘图标宿主、图标绘制、右键菜单、交互编排
│  ├─ UI/       弹出面板、音量滑块、原生阴影
│  └─ assets/app.ico
├─ docs/        界面截图
├─ tests/       单元测试工程
├─ build.ps1 / test.ps1
└─ 使用说明.txt / 使用说明-极简版.txt
```

模块之间通过 `IAudioDeviceService`、`IAudioVolumeService`、`IThemeProvider`、`ITrayIconHost` 等接口通信，具体实现只在 `AppHost` 里装配；`FlyoutViewModel` 负责数据，`FlyoutWindow` 只负责渲染与交互。

### 隐藏命令行参数（排错用）

| 参数 | 说明 |
| :-- | :-- |
| `--diag <文件>` | 导出权限级别、托盘注册能力、主题、所有活动设备及音量/静音状态 |
| `--switch-test` / `--volume-test` | 验证默认设备切换 / 音量静音读写（回写当前值，不改变实际设置） |
| `--check-env <文件>` | 只检查运行环境：权限、任务栏窗口、托盘注册能力、主题 |
| `--preview <PNG> [--apps]` | 离屏渲染面板为 PNG（无阴影，适合像素级检查 UI） |
| `--screenshot <PNG> [--demo] [--apps]` | 显示面板并截图，包含原生 DWM 阴影 |
| `--capture <PNG>` | 实际弹出面板并截取自身窗口 |
| `--appstest <TXT>` | 应用音量接口自检：枚举会话、写入并回读音量/静音 |
| `--verify <TXT>` | 综合自检：权限、托盘、默认设备与音量、开机启动、面板显示 |
| `--uitest <TXT>` | 界面交互自检：隐藏/持久化、切换设备、静音、拖动音量、静音图标保持 |
| `--trayicons <PNG>` | 生成托盘图标在各尺寸、各音量状态下的矢量预览 |
| `--traytest <TXT>` | 托盘图标动态逻辑自检：音量 / 静音 / 主题变化时的图标与提示 |
| `AUDIOSWITCH_FORCE_THEME=light\|dark` | 强制使用浅色 / 深色主题 |
| `AUDIOSWITCH_LOG_FILE=<文件>` | 指定日志输出位置 |
| `AUDIOSWITCH_SILENT_ERRORS=1` | 启动失败时不弹提示框（自动化测试用） |

</details>

## 许可证

[MIT](LICENSE) © 2026 IzuhaRui
