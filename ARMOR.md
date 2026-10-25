# MyIME 护甲体系（防崩溃 / 防卡死 / 穿透沙盒）

护甲目标：**在任何宿主、任何环境下，MyIME 绝不让宿主卡死、崩溃、未响应；候选窗能弹就弹，弹不了就兜底上屏或直通英文。**

## 护甲分层总览

| 层 | 能力 | 状态 | 位置 |
|---|---|---|---|
| ① 通信超时降级 | 管道 Query 超时(406ms)自动断连，引擎卡住不阻塞宿主 | ✅ | `PipeClient.cpp` |
| ① 失败冷却 + 内置兜底 | 连续失败达阈值判定引擎"死亡"，冷却期内回退内置小词库 | ✅ | `PipeClient.cpp` |
| ① 引擎看门狗 | 引擎被外部强杀后自动拉起（进程去重），候选窗自动恢复 | ✅ | `PipeClient.cpp` |
| ① 接口调用保护 | RunComposeAction / CalcCompositionPos 判 HRESULT，失败放行不崩溃 | ✅ | `TfEditSession.cpp` |
| ① 永不阻塞主线程 | 异步读管道 + 超时，TSF 在宿主 UI 线程运行也绝不卡死 | ✅ | `PipeClient.cpp` |
| ② 特权通信隧道 | 管道 DACL 显式允许 ALL APPLICATION PACKAGES，穿透 AppContainer 沙盒 | ✅ | `ImePipeServer.cs` |
| ③ 宿主识别器 | GetModuleFileNameW 记录当前宿主(chrome/msedge/notepad/WINWORD…) | ✅ | `TextService.cpp` |
| ④ 提权进程护甲 | UAC/任务管理器等提权进程禁用独立候选窗(只上屏)，防渲染崩溃 | ✅ | `TextService.cpp` |

## 各层实现细节

### ① 通信超时降级（护甲第 1 层）
- 引擎不响应时，`CPipeClient::Query` 用 OVERLAPPED 异步读 + 超时（实测 406ms 自动断连），**绝不永久阻塞 TSF 组合线程**。
- `GetCandidates` 在引擎判定死亡时回退内置小词库，宿主按键零卡顿。

### ① 引擎看门狗（护甲第 1 层，引擎恢复）
- `EnsureEngineRunning()`：CreateToolhelp32Snapshot 去重检查 `ImeApp.exe` 是否在跑，不在则 CreateProcess 隐藏窗口拉起。
- 挂在三处：`Connect` 的 `ERROR_FILE_NOT_FOUND`、死亡冷却期 `GetCandidates`/`SendShow`/`SendHide`。
- 引擎被系统/安全软件强杀后，下一次按键会自动拉回，候选窗恢复。

### ② 特权通信隧道（护甲第 2 层，穿透沙盒）—— 本轮核心修复
- 根因：引擎管道默认 DACL 只允许当前用户，Edge/Chrome 沙盒(AppContainer)被拒，候选窗不弹。
- 修复：`CreateNamedPipeW` P/Invoke 手动建管道，DACL 加入：
  - 当前用户（ReadWrite）
  - **ALL APPLICATION PACKAGES** `S-1-15-2-1`（ReadWrite）→ 覆盖所有打包/沙盒应用
  - 受限代码 RestrictedCodeSid（ReadWrite）
- 已验证：Edge 候选窗弹出、跟随光标、选词上屏全通。

### ③ 宿主识别器（护甲第 3 层）
- `Activate` 里 GetModuleFileNameW 拿宿主进程名，写入日志 `host=msedge.exe` 等。
- 用途：诊断 + 后续为特殊宿主做差异化处理。

### ④ 提权进程护甲（护甲第 4 层）
- `IsElevatedProcess()`：OpenProcessToken + TokenElevation 判断当前进程是否提权。
- 提权进程（任务管理器、UAC 提示、管理员工具）**禁用独立候选窗**，只上屏不弹窗，防止 WPF 候选窗渲染不稳定。

## 结论
护甲 1/2/3/4 层已全部落地。宿主驱动差异化处理（第③④层交集）可作为后续扩展点：
- 全屏游戏 → 可加"不弹独立候选窗"（避免遮挡）。
- 已知 TSF 冲突软件 → 可加白名单/黑名单。
- Imm32 降级兜底（搜狗式）→ 独立大工程，当前 TSF 已全通，暂缓。
