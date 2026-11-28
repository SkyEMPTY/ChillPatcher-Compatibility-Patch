# ChillPatcher Compatibility Patch（非官方兼容修复）

针对 **Chill with You Lo-Fi Story** 的模组 **ChillPatcher** 在游戏更新后失效的问题，做的一整套兼容修复与增强。

> 本项目是**非官方**的第三方兼容补丁，与原作者、游戏开发商均无隶属关系。

## 原项目

- **原模组项目**：<https://github.com/BeyondtheApex/ChillPatcher>
- **原作者**：BeyondtheApex
- **游戏**：Chill with You Lo-Fi Story（Steam）
- **模组版本基线**：ChillPatcher 1.3.4.2

请优先支持原项目。本项目只包含兼容修复相关的源码/补丁工具，**不包含**原模组的二进制、游戏文件或美术资源。

## 修复/适配内容

- **BepInEx / Doorstop 加载**
  - 补全 `BepInEx/core`（含 `BepInEx.Preloader.dll`）
  - 同时安装 `version.dll` + `winhttp.dll` 双代理，规避 Steam Overlay / 其他软件抢先加载系统 DLL
  - `ignore_disable_switch = true`
- **网易云**
  - 收藏歌曲分批请求（每批 800 首），避免一次 7000+ ID 触发接口 400
  - 歌单多 Tag 修复：已有歌曲追加 `TagIds`，自定义歌单不再为空
  - 歌词改走公开接口 `/api/song/lyric`
- **QQ 音乐**
  - 歌词改走公开接口，并对歌词窗口返回 base64 编码的 LRC
- **番茄钟**
  - 适配新版 `PomodoroService` / `PomodoroTimerService`
  - 启动、暂停、继续、跳过、重置可用；工作/休息/循环时长的修改按钮暂未适配
- **UI**
  - 顶部按钮两列排布，避免右侧图标被挤出屏幕
  - 启动器可单独隐藏/呼出（文件标记 `window-states/launchpad-hidden.flag` 跨 UI 实例同步）
  - 歌词背景透明度：默认 25%，可选 0/25/50/75/100%；只改背景层 alpha，文字和按钮保持不透明
  - 透明度按钮悬停才显示；低透明度时自动切换为浅底深字
  - 窗口拖动节流
- **队列续播**
  - 延迟恢复队列，等歌单模块导入完成后再按 UUID 恢复，避免“每次打开都要重新选歌”
- **安装器**
  - 一键安装 / 修复 / 覆盖更新 / 卸载
  - 覆盖安装保留 `BepInEx/config/com.chillpatcher.plugin.cfg`、网易云 cookie、QQ cookie、Rime 词库、窗口布局
  - 清除网易云登录缓存
  - 读取日志 / 诊断（含歌词诊断、关键文件、代理状态、BepInEx/Player.log）

## 仓库结构

```
Installer.cs                  WinForms 一键安装/卸载/诊断安装器
NeteaseFix/NeteaseFix.cs      运行时兼容插件（网易云分块、歌单多Tag、歌词、QQ歌词、队列重试）
patches/                      Mono.Cecil IL 补丁工具
  PatchChillPatcher.cs        主模组适配（Harmony 目标、移除失效补丁、UI 修正）
  PatchNeteaseModule.cs       网易云模块 IL 补丁
  PatchQQModule.cs            QQ 音乐歌词 IL 补丁
  PatchPomodoroCompat2/3.cs   番茄钟事件桥/跳过/重置兼容
  PatchPlaybackState.cs       播放状态 Tag 失效保护
  PatchDelay.cs               队列恢复延迟（等歌单导入）
  PatchGameApiBridge.cs       游戏事件桥容错
  PatchMod.cs                 Doorstop/代理相关
tools/                        Cecil 调试工具（dump/引用/调用者查找）
```

## 使用

普通用户请使用 Release 中的 `ChillPatcher_Installer.exe`（如提供），或自行按原项目方式安装后使用本项目修复。

安装器支持：

```
ChillPatcher_Installer.exe --install "D:\Steam\steamapps\common\Chill with You Lo-Fi Story"
ChillPatcher_Installer.exe --uninstall "..." 
ChillPatcher_Installer.exe --clear-cache
ChillPatcher_Installer.exe --diag "..."
```

覆盖安装会保留已有个人配置；卸载会把 `BepInEx`、`version.dll`、`doorstop_config.ini` 移到 `ChillPatcher_uninstalled_<时间>`。

## 构建

本项目不附带 `payload.zip`、游戏 DLL、原模组 DLL 或安装包（体积/版权原因）。

1. 按原项目说明安装 ChillPatcher 到游戏目录；
2. 用 .NET Framework 4.8 的 `csc.exe` 编译安装器：

```powershell
csc /target:winexe /out:ChillPatcher_Installer.exe `
    /resource:payload.zip,payload.zip `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll `
    /r:System.Windows.Forms.dll /r:System.IO.Compression.dll `
    /r:System.IO.Compression.FileSystem.dll Installer.cs
```

3. `patches/` 中的工具使用 Mono.Cecil（`Mono.Cecil.dll` 需自行获取），输入为原模组/模块 DLL，输出为适配后的 DLL；
4. `NeteaseFix` 使用 BepInEx 5 + UnityEngine + Newtonsoft.Json 引用编译，放入 `BepInEx/plugins/00_NeteaseFix/`。

具体 IL 补丁顺序和偏移依赖游戏/模组版本，升级后需重新用 `tools/` 里的 dump 工具核对。

## 免责声明

- 本项目仅用于学习、研究与个人兼容性修复；
- 不包含游戏本体、原模组二进制、商业美术/音频资源；
- 使用前请自行备份游戏目录与存档；
- 因使用本补丁造成的任何问题由使用者自行承担；
- 原模组版权归 BeyondtheApex 所有，游戏版权归其开发商/发行商所有。

## License

本项目新增的兼容修复代码以 **MIT License** 发布（见 `LICENSE`）。原 ChillPatcher 及其资源仍遵循其原有授权，不在本仓库的 MIT 授权范围内。
