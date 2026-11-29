# 导入新歌（分轨导入、立体声分离与歌曲包跨设备导入）

本文档说明在 `WwiseUpmix` 播放器中导入新歌的素材格式、工具依赖、歌曲包制作方式，以及在另一台播放设备（包括未安装 Wwise 的设备）上的导入步骤。

## 1. 支持的素材格式与命名识别规则

### 分轨 WAV 格式要求
- 容器：`RIFF/WAVE`（`.wav`）
- 编码：16 / 24 / 32 位 PCM（`format = 1`）、32 位 IEEE Float（`format = 3`，常见于 MSST / DAW 导出）及 `WAVE_FORMAT_EXTENSIBLE`（`0xFFFE`）
- 校验规则：
  - 自动拒绝空文件、损坏头部、截断文件或时长为 0 的 WAV。
  - 若多条已选分轨时长差超过 `100 ms`，界面会给出对齐警告，提示核对起点。
  - 若同时选择“伴奏（`Instrumental`）”与任意细分乐器轨（`Bass` / `Drums` / `Guitar` / `Piano` / `Other`），界面会发出叠播提醒，默认将伴奏总轨静音，并提供一键“跳过伴奏总轨”。
  - 允许仅包含部分分轨的曲目（例如 2 轨、3 轨或 6 轨），播放器仅为歌曲实际具有的分轨创建空间发声对象。

### 中英文角色自动识别规则
扫描文件夹时按以下优先级自动识别 8 个既有 Wwise 分轨角色（可在导入确认界面手动改派或跳过）：

| 角色 ID | 界面名称 | 匹配示例（中英文 / MSST 导出） |
| --- | --- | --- |
| `Harmony` | 和声 | `（和声）`、`(和声)`、`_Vocals_instrumental（和声）`、`instrumenta（和声）l`、`harmony`、`backing_vocals`、`bgv`、`chorus` |
| `Vocal` | 人声 | `（人声）`、`(人声)`、`（主唱）`、`noreverb（人声）`、`noreverb`、`_vocals`、`vocals`、`vocal`、`lead` |
| `Instrumental` | 伴奏 | `（伴奏）`、`(伴奏)`、`_instrumental`、`instrumental`、`accompaniment`、`karaoke`、`no_vocals`、`inst` |
| `Drums` | 鼓 | `_drums`、`drums`、`drum`、`鼓`、`打击乐`、`架子鼓` |
| `Bass` | 贝斯 | `_bass`、`bass`、`贝斯`、`贝司`、`低音` |
| `Guitar` | 吉他 | `_guitar`、`guitar`、`吉他` |
| `Piano` | 钢琴 | `_piano`、`piano`、`钢琴`、`键盘`、`keys`、`keyboard` |
| `Other` | 其他乐器 | `_other`、`other`、`其他`、`其它`、`笛`、`弦乐`、`管乐`、`乐器` |

说明：去混响阶段产出的 `reverb.wav` 及无法识别的文件名（如原始麦克风录音 `mic1男1_008.wav`）默认标记为“跳过”，用户可在确认表中手动指定角色。

---

## 2. 工具依赖与路径配置

播放器会自动检测本机工具路径，也可在播放器内 **“导入新歌 → 工具配置”** 手动修改并保存（持久化在 `<persistentDataPath>/UserSongs/import_settings.json`）：

| 能力 | 依赖项 | 默认检测位置 |
| --- | --- | --- |
| 导入分轨文件夹（现场生成 SoundBank） | Python 3、`build_user_song.py`、模板工程 `Ambisonics.wproj`、匹配版本的 `WwiseConsole`（2025.1.8.9170） | 自动向上搜索仓库根的 `build_user_song.py` 及标准 Wwise 安装路径 |
| 从立体声原曲自动分离（CLI 直连） | 解压后的 `AudioSeparation-Demo`（含 `runtime/python.exe`、`engine/worker.py`、预训练权重及 `ffmpeg`） | 仓库根 `AudioSeparation-Demo/` 或 `Tools/AudioSeparation-Demo/`（均已 gitignore） |
| 立体声分离独立 GUI 衔接 | `AudioSeparation-Demo/AudioSeparation.exe` | 同上 |
| 导入已生成歌曲包（免 Wwise） | **无外部工具依赖**（仅需播放器本身） | 适用于普通播放设备 / 实验室 macOS 播放机 |

---

## 3. 持久化目录结构与运行机制

- 用户歌曲目录：
  - Windows：`%USERPROFILE%\AppData\LocalLow\DefaultCompany\WwiseUpmix\UserSongs\`
  - macOS：`~/Library/Application Support/DefaultCompany/WwiseUpmix/UserSongs/`
- 目录内容：
  - `library.json`：用户曲库索引（记录稳定 ASCII `id`、允许中文/空格/重名的 `title`、`durationMs`、`bank`、`eventSuffix`、`roles`、`muteInstrumentalByDefault`）。
  - `SoundBanks/<Platform>/Stems_<songId>.bnk`：单曲 Wwise SoundBank（仅包含本曲实际存在的分轨 Sound/Event 与媒体，复用现有 `Init.bnk` 的 Master/Room/Hall B 总线与 3 段 EQ RTPC，不修改 `StreamingAssets`）。
  - `import_settings.json`：已保存的工具路径与分离参数。
  - `SeparationJobs/`：立体声分离任务的工作与输出目录。
- 启动时 `SongLibrary` 通过 `LoadedSoundBank.RegisterBasePath` 注册 `UserSongs/SoundBanks/<Platform>`，读取 `library.json` 并过滤缺失 `.bnk` 的无效项，确保重启后新歌仍然可用。
- 导入流程遵循“全部就绪并经 Wwise 加载验证后再登记曲库”原则，中途取消或失败不会留下无法播放的残余曲目。

---

## 4. 在播放器中导入第一首歌

1. 启动播放器后按 **`Esc`** 打开分轨混音界面。
2. 点击 **“导入新歌”**（或点击 **“整首换歌”** 后点击 **“＋ 导入新歌”**）。
3. 按素材类型选择对应标签页：
   - **导入分轨文件夹**：
     1. 点击 **“浏览…”**（或直接粘贴含中文的文件夹路径）并点击 **“扫描分轨”**。
     2. 修改歌曲显示名，在分轨列表中核对自动识别的角色；对误识别或未识别的文件点击 **“切换角色”** 或 **“跳过”**，消除重复角色提示。
     3. 若同时存在伴奏与乐器分轨，保持“默认静音伴奏总轨”勾选或点击 **“跳过伴奏总轨”**。
     4. 点击 **“开始导入并生成 Wwise 音库”**，观察阶段进度（可随时点击 **“取消任务”**，失败可点击 **“重试”**）。
     5. 完成后自动回到混音界面、选中新歌并起播；只为实际存在的分轨创建 3D 发声对象。
   - **从立体声原曲导入**：
     1. 若本机已解压 `AudioSeparation-Demo`（检测到 CLI 引擎）：点击 **“选择原曲…”**，选择分离模式（推荐 **六轨分离**）和设备（**自动（优先 GPU）** / **仅 CPU**），点击 **“开始音源分离”**。界面实时显示阶段与进度百分比，完成后自动跳转到“导入分轨文件夹”的角色确认界面，核对后点击 **“开始导入并生成 Wwise 音库”**。
     2. 若仅使用独立 GUI：点击 **“打开独立分离工具”**，将结果导出到提示目录，分离完成后点击 **“已分离完成，选择导出目录继续导入”**。
   - **导入歌曲包（免 Wwise）**：
     1. 点击 **“选目录…”** 或 **“选 ZIP…”** 选择预先制作好的歌曲包，可按需填写自定义显示名。
     2. 点击 **“导入歌曲包并立即播放”**，无需安装 Wwise 即可直接入库并播放。

---

## 5. 制作跨平台歌曲包与在另一台设备上导入

当播放设备（例如实验室 macOS 7.1.4 播放机）未安装 Wwise Authoring / WwiseConsole 时，可在开发机上通过 `build_user_song.py` 一次性生成包含 `Windows` 和 `Mac` 双平台音库的便携歌曲包：

### 步骤 A：在装有 Wwise 的开发机制作歌曲包
1. 准备清单文件 `song-manifest.json`（UTF-8）：
   ```json
   {
     "id": "usr_my_first_song",
     "title": "夜空中最亮的星",
     "roles": {
       "Vocal": "D:/path/to/vocals.wav",
       "Harmony": "D:/path/to/harmony.wav",
       "Other": "D:/path/to/other.wav"
     }
   }
   ```
2. 运行单曲构建命令并导出 `.zip`（或目录）歌曲包：
   ```powershell
   python build_user_song.py `
     --wproj "D:\Wwise\WwiseProjects\Ambisonics\Ambisonics.wproj" `
     --wwise-console "D:\Wwise\Wwise_2025.1.8.9170\Authoring\x64\Release\bin\WwiseConsole.exe" `
     --manifest "song-manifest.json" `
     --output-dir "D:\temp\UserSongsWork" `
     --platforms Windows Mac `
     --package-out "D:\temp\夜空中最亮的星.upmixsong.zip"
   ```
3. 生成的歌曲包包含：
   - `song.json`（歌曲 ID、标题、时长、分轨列表、伴奏默认静音标记等）
   - `SoundBanks/Windows/Stems_<id>.bnk`
   - `SoundBanks/Mac/Stems_<id>.bnk`

### 步骤 B：在另一台播放设备上导入歌曲包
1. 将 `.upmixsong.zip`（或解压后的歌曲包目录）拷贝到目标设备（无需安装 Wwise 或 Python）。
2. 打开播放器，按 **`Esc`** → 点击 **“导入新歌”** → 切换到 **“导入歌曲包”**。
3. 选择该 `.zip` 或目录，点击 **“导入歌曲包并立即播放”**。
4. 播放器会自动校验 `song.json` 与当前平台（`Windows` 或 `Mac`）的 `.bnk`，将其原子复制到本机 `UserSongs/SoundBanks/<Platform>/`，经 Wwise 加载验证后登记到 `library.json` 并立即播放。重启播放器后曲目保持可用。
