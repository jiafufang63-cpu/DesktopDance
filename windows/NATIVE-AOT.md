# Windows Native AOT

Windows 版统一使用 .NET 11 Native AOT、Win32 控件、GDI+ 和显式 COM。项目默认设置 `PublishAot=true`、`win-x64`、自包含发布和 `OptimizationPreference=Size`；全部 C# 代码在 `src/` 中维护。
控制面板采用白底紧凑布局、灰色矩形滑块、灰色小标题和加粗 Esc 提示，并按语言及状态文字自动调整窗口大小。
本机实际测试结果及未验证项见 [NATIVE-AOT-TEST-RESULTS.md](NATIVE-AOT-TEST-RESULTS.md)。

## 构建

需要 Windows x64、.NET 11 SDK，以及 Visual Studio / Build Tools 的 **Desktop development with C++** 工作负载（包含 MSVC x64 工具和 Windows SDK）。
仓库根目录的 `global.json` 使用 SDK 11.0.100，允许同一 SDK 功能版本带内的补丁更新，不使用预览 SDK；CI 使用同一配置。

在仓库根目录执行：

```powershell
pwsh -File windows/build-native.ps1
```

或者直接：

```powershell
dotnet publish windows/DesktopDance.csproj -c Release -o windows/artifacts/native
```

产物为 `windows/artifacts/native/DesktopDance.exe`，不需要安装 .NET，不需要解包托管运行库。
PDB 默认不随产物发布；需要原生调试符号时传入 `-p:NativeDebugSymbols=true`。
Release 默认设置 `DebugType=none`，避免 .NET 11 根据托管调试设置重新开启原生符号；显式开启原生符号时保留调试支持。
原生版当前只验证了 `win-x64`，未验证 Windows ARM64。

默认以体积为优先优化。当前本机产物约 2.96 MiB，比相同源码的 .NET 8 默认配置减少约 12.5%；这只是本项目实测值。
需要比较默认均衡优化时，可在发布命令中传入 `-p:OptimizationPreference=Balanced`。

项目不包含桌面 UI 框架或第三方音频包，不使用 `PublishSingleFile`、压缩或运行库自解压参数。

构建脚本还支持已有便携链接器和库路径：

```powershell
pwsh -File windows/build-native.ps1 -LinkerPath C:\tools\lld-link.exe -NativeLibraryPath 'C:\sdk\um\x64;C:\sdk\ucrt\x64;C:\msvc\lib\x64'
```

库目录必须提供完整的 Windows SDK 与 MSVC CRT 库；一般机器直接安装上述 C++ 工作负载即可。

## 测试

使用 PowerShell 7。在仓库根目录执行：

```powershell
# 原生 PE 验证、动态代码禁用检查、完整算法自检、桌面 COM 读取、四种舞步离屏绘图
pwsh -File windows/test-native.ps1

# 在当前交互式桌面打开窗口，操作每个控件、恢复桌面，并强制结束跳舞进程后复核
pwsh -File windows/test-native.ps1 -Live

# 输出设备有声音且未静音时：额外播放约 17 秒低音量的 128 BPM 测试底鼓，
# 用真实 WASAPI loopback 数据验证采集和节拍检测
pwsh -File windows/test-native.ps1 -Live -Audio
```

`-Live` 会短暂显示舞台并测试全局 Esc，不创建或移动任何桌面文件，不保存测试中改动的设置。
强制结束测试只结束脚本启动的测试进程。测试期间请避免自行调整桌面图标，否则位置复核会报告差异。
`-Audio` 不会更改系统音量或静音状态；设备静音时收到全零样本会按失败报告，不能当成声音测试通过。

报告默认保存在 `windows/artifacts/tests/`：

- `binary.txt`：x64 PE、空 CLR 目录、大小、SHA256；程序内部另验证 `RuntimeFeature.IsDynamicCodeSupported == false`。
- `selftest/selftest.txt` 和 `native-*.png`：动作、算法、COM 和四种队形绘图。
- `live/livetest.txt`、`panel-*.png`、`stage-*.png`：原生控件操作与实际状态、显示文字及画面。
  下拉框测试打开真实 Win32 列表，用鼠标/键盘消息触发控件通知，覆盖四种模式及篮球、语言选择。
- `live/livetest-kill.txt`：跳舞中强制结束进程后，舞台消失、所有图标位置不变。
- `audio/audiotest.txt`：真实音频回环与 128 BPM 检测。

`.github/workflows/windows-build.yml` 构建和测试原生程序，生成 `DesktopDance-win`、`selftest` 和 `livetest` artifacts；测试通过后，main 分支更新已有的 win-v1.0 Release，v 标签上传到对应 Release。
托管 CI 机器通常没有可用声音输出，因此 CI 不运行 `-Audio`。

## 实现

项目只有 `src/` 中的一套原生实现：

| 部分 | 原生实现 |
| --- | --- |
| 控制窗口、消息循环 | Win32 控件、窗口消息、UI 调度器；支持 Tab 键和中英文切换 |
| 舞台 | GDI+ 透明图标、旋转、缩放、名称、壁纸；DIB 缓冲和 BitBlt |
| 桌面与应用图标 | 显式 COM vtable、`IFolderView`、`IShellItemImageFactory`；不依赖 RCW / IDispatch 动态调用 |
| 系统声音 | 专用 MTA 线程上的 WASAPI loopback；支持 float32 和 PCM16/24/32，输出设备切换后重连 |
| 原生测试 | 真正操作 Win32 控件并核对舞台状态；直接 COM 播放低音量测试信号 |

`src/Beat.cs` 负责节拍分析，`src/Audio.cs` 负责 WASAPI 采集，舞步、动作解析和控制器分别在对应文件中。JSON 继续使用 `JsonDocument` / `Utf8JsonWriter`，无需反射序列化。
原生构建禁用内置 COM 互操作和 JSON 反射，裁剪/AOT 警告按错误处理。
所有真实图标始终保持原位；只有本程序自己的窗口和图像资源发生变化。
