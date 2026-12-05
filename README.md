<p align="center">
  <img src="docs/icon.png" width="92" height="92" alt="StudyLeaf 随课 4.0 图标" />
</p>

<h1 align="center">随课 StudyLeaf 4.0</h1>

<p align="center">
  <strong>轻量、优雅、面向 Windows 的 AI 学习笔记与复习工作台</strong><br/>
  悬浮球无感采图 · 视觉看图公式还原 · 离线 KaTeX 排版 · 侧边刻度极速定位 · 一键自测
</p>

<p align="center">
  <a href="https://github.com/eason7467-sys/StudyLeaf/releases/latest">
    <img src="https://img.shields.io/badge/Download-Windows%20x64%20v4.0.0-6886ff?style=for-the-badge" alt="Download v4.0.0" />
  </a>
  <img src="https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0078D6?style=for-the-badge" alt="Windows 10/11" />
  <img src="https://img.shields.io/badge/Runtime-WebView2%20%2B%20.NET%204.x-44c48c?style=for-the-badge" alt="WebView2" />
  <img src="https://img.shields.io/badge/License-MIT-e59556?style=for-the-badge" alt="MIT License" />
</p>

---

## 界面一览

### 深色工作台 × 离线 KaTeX 数学排版
支持 Linear 质感深色主题与 Craft 暖纸浅色主题，以及靛蓝、松绿、琥珀、玫瑰 4 套主题强调色；支持自由调节字号（`8px ~ 24px`）、整页画幅缩放（`70% ~ 220%` + 一键适宽）以及卡片正文直接点击原地编辑。

<p align="center">
  <img src="docs/dark-workspace.png" alt="深色主题复习工作台" width="880" />
</p>

<details>
<summary>点击查看浅色纸张主题与左侧「快速定位幅条」效果</summary>

<br/>

**Craft 暖纸浅色主题：**
<p align="center">
  <img src="docs/light-craft.png" alt="浅色纸张主题" width="860" />
</p>

**左侧刻度定位幅条（悬停展开目录 + 滚轮按条目步进 + 8px 紧凑字号）：**
<p align="center">
  <img src="docs/outline-rail.png" alt="左侧刻度定位幅条与8px字号" width="860" />
</p>

</details>

---

### 极简待收卡 × 黑洞曲面吸入动效
全局 `Ctrl+Alt+S` 框选截图（原生适配多屏异构 DPI，如 `125% + 250%` 混搭），弹出无冗余边框的极简浮动预览卡：点击「收进随课」或直接拖向桌面悬浮球，触发 64 切片曲面漏斗黑洞吸入特效，无感归档进当前课程/章节。

<p align="center">
  <img src="docs/pending-capture.png" alt="极简待收浮卡" width="460" />
</p>
<p align="center">
  <img src="docs/blackhole-vortex.png" alt="黑洞曲面漏斗吸入三连帧" width="860" />
</p>

---

## 核心特性

- **悬浮球极速采集**：缩成桌面悬浮球继续听课，支持框选截图（`Ctrl+Alt+S`）、剪贴板粘贴（`Ctrl+Alt+V`）、拖拽本地图片/音频、以及语音口述（录音启动时自动锁定当前课程与最新截图，说一句「帮我总结一下我传的截图」即可自动整理）。
- **视觉模型优先看图 + 离线 OCR 兜底**：在线且配置视觉模型时直接精准识别复杂数学/物理/化学公式与板书；离线或纯文本模型时自动静默切换 Windows 本地 OCR，支持随时点击「AI 重新看图」升级旧笔记。
- **沉浸阅读与高效导航**：
  - 左侧极简刻度定位幅条：悬停展开目录、点击平滑定位、滚轮放在刻度条上按条目尺度逐格翻跳、按住拖动快速扫览；
  - 左侧栏课程与章节均支持**按住拖动调整顺序**（持久化至 `shelf-order.json`，同步联动正文顺序）；
  - 左上角提供「折叠侧栏」与「折叠顶部工具栏」双按钮，一键切换满屏沉浸阅读。
- **离线自包含讲义与自测**：内置完整离线 KaTeX 字体与渲染引擎，支持一键生成四选一/问答自测题，并支持导出单文件离线 HTML 复习讲义。
- **隐私与零侵入**：所有笔记、原图与录音均保存在本机 `%LOCALAPPDATA%\StudyLeaf`，API 密钥通过 Windows DPAPI 加密保护，不上传任何第三方统计。

---

## 下载安装（普通用户）

1. 前往 [**Releases 最新版本**](https://github.com/eason7467-sys/StudyLeaf/releases/latest) 下载 `StudyLeaf-Setup-4.0.0.exe`（或 `StudyLeaf-Windows-4.0.0.zip` 解压运行）。
2. 双击运行安装程序，约 2 秒完成安装并自动创建桌面「随课」快捷方式（体积约 1.2 MB，基于 Windows 10/11 自带 WebView2 运行时，无需安装额外大型环境）。
3. 打开后点击左下角「设置」，填入你自己的 OpenAI 兼容接口地址与 API 密钥（如 DeepSeek、通义、OpenAI、Gemini 兼容端点等）即可开始整理笔记。

> **升级提示**：如已安装过随课 3.x / 4.0 旧版，直接覆盖安装即可，原有课程、截图与设置会自动继承，不会被覆盖。

---

## 从源码编译（开发者）

本仓库**无需安装 Visual Studio、Node.js 或 .NET SDK**——直接使用 Windows 10/11 系统自带的 .NET Framework 4.x 编译器即可 3 秒构建：

```powershell
git clone https://github.com/eason7467-sys/StudyLeaf.git
cd StudyLeaf
.\Build.ps1
```

编译完成后会在当前目录生成 `StudyLeaf.exe`，直接运行即可：

```powershell
# 启动应用
.\StudyLeaf.exe

# 运行隔离数据自检
.\StudyLeaf.exe --self-test ".\QA-SelfTest"
```

### 目录结构

```text
StudyLeaf/
├── Build.ps1              # 一键零依赖编译脚本（调用系统 csc.exe）
├── Core.cs                # 存储引擎、DPAPI 加密、AI 接口与 HTML 导出
├── ChapterBook.cs         # 课程章节树与自动归章逻辑
├── CaptureHotkey.cs       # 全局截图快捷键管理
├── CaptureNative.cs       # 多屏异构 DPI 截图、待收卡与黑洞吸入动效
├── FloatingBall.cs        # 桌面悬浮球与重力吸附提示
├── HostApp.cs             # WebView2 宿主桥接、音频录制与排序持久化
├── Appearance.cs          # 主题配置 DTO
├── ReadImage.ps1          # Windows 原生本地 OCR 兜底脚本
├── StudyLeaf.ico          # 7 尺寸混合标准 Windows 图标（16px~256px）
├── ui/                    # 现代 Web 前端界面（HTML/CSS/JS + 离线 KaTeX）
├── lib/                   # WebView2 WinForms 桥接库（win-x64）
├── installer/             # 单文件自解压安装器源码（Setup.cs）
└── docs/                  # README 展示截图
```

---

## 开源协议

本项目基于 [MIT License](LICENSE) 开源。
