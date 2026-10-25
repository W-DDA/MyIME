# ImeTs —— MyIME 的 TSF 文本服务（迁移工程）

把 MyIME 从"低级键盘钩子 + SendInput 上屏"迁移到 Windows **TSF（Text Services Framework）**，
让输入法原生融入系统、支持更多应用、不再与其它输入法抢占全局钩子。

## 为什么用 C++ 而不是 C#

- TSF 文本服务是进程内 COM 组件，会被 msctf 加载进前台应用进程。
- .NET 托管 COM 注入任意应用进程不稳定、依赖运行时；行业实践（Weasel/Rime 等）都用 C++。
- 引擎逻辑（ImeCore，C#）仍可复用：C++ 服务通过命名管道与 ImeApp/ImeCore 通信取候选。

## 当前状态：Phase 1 + Phase 6（TSF 全链路，可编译、可单测）

**Phase 1（骨架）已完成**
- COM 服务器导出（`DllGetClassObject`/`DllRegisterServer`/`DllUnregisterServer`）
- `CTextService` 实现 `ITfTextInputProcessor` + `ITfThreadMgrEventSink` + `ITfKeyEventSink`
- 生命周期：`Activate` 注册线程管理/按键 sink，`Deactivate` 拆除

**Phase 3（组合与上屏）已完成（逻辑层可单测，编辑层可编译）**
- `CComposer` 组合状态机（纯逻辑）：开始/更新/提交/取消/直插标点；26/26 单测
- `TfEditSession` 适配层：`ITfContextComposition::StartComposition` + `ITfRange::SetText` + `EndComposition` 提交/取消，替代 SendInput
- 接入 `OnKeyDown`：字母开/续组合、空格/回车提交、退格更新、Esc 取消、标点直插
- 当前提交文本默认 = 拼音缓冲（占位）；Phase 4/6 通过 `SetCommitOverride` 注入候选
- 仍在 `MYIME_TS_PHASE3` 门控下：**默认 0 = 放行所有按键，不吞键**。运行时需显式置 1 + 注册

**Phase 4（候选列表）已完成（逻辑层可单测）**
- `CCandidateModel` 候选数据模型：候选列表/分页/当前页/数字键选中；28/28 单测
- `ICandidateProvider` 候选源抽象 + `CBuiltinProvider` 内置兜底源（少量常用词，演示链路）
- 接入组合流程：字母/退格后刷新候选，数字 1-9 选词（写入 `SetCommitOverride`），PgUp/PgDn/+/- 翻页
- 当前默认候选（第一项）即提交文本；正式候选来自 Phase 6 的 ImeCore 引擎

**Phase 5（显示属性）已完成（逻辑层可单测，编辑层可编译）**
- `DisplayAttrs` 显示属性数据层：组合下划线（灰字+实线）与选中态样式；23/23 单测
- `CandidateView` 候选视图构建器：候选模型转候选窗展示状态，契约对齐 WPF 候选窗
- `ApplyDisplayAttribute`：写 `GUID_PROP_ATTRIBUTE` 属性到组合 range，组合开始/更新时打上下划线
- 注：此 mingw 头未声明 `ITfDisplayAttributeProvider`/`ITfEnumDisplayAttributeInfo`，故直接用属性写 range

**Phase 6（接入引擎）已完成（两端协议回环验证）**
- `CPipeClient`/`CPipeProvider`：C++ TSF 服务侧命名管道客户端，实现 `ICandidateProvider`，失败回退内置兜底；回环测试 10/10
- `ImePipeServer`（C#，ImeCore）：命名管道服务端，接 `PinyinEngine.GetCandidatesFor` 取候选；配对回环 3/3
- 协议：请求 `<pinyin>\n`，响应 `<c1>\t<c2>...\n`（UTF-8）；管道 `\\.\pipe\MyIME_Engine`

## 安全策略：在组合/上屏（Phase 3）就绪前不吞任何按键；注册默认 `Enable=0`，走 HKCU。

## 后续（可选增强）

- **灰度替换钩子（入口已就绪）**：ImeApp 已常驻引擎管道服务端（`\\.\pipe\MyIME_Engine`）并内置 `UseTsf` 开关（`HKCU\Software\MyIME\UseTsf`，默认 0）。灰度切换方式：
  - 保持 `UseTsf=0`：沿用钩子方案（默认，安全，行为不变）
  - 设 `UseTsf=1` + `register.bat`：不装钩子，改由 TSF 服务接管输入
  - 回滚：`unregister.bat` 并/或把 `UseTsf` 改回 0
- **候选窗驱动 ✅ 已完成**：协议扩展 `@SHOW`/`@HIDE` 命令（无响应），TSF 服务经管道把候选窗显示状态推回 ImeApp，由 WPF 候选窗渲染（UI 线程 Dispatcher 调度）。回环测试 C++ 16/16、C# 5/5，运行时实测 ImeApp 候选窗被驱动显示/隐藏
- 可选：模糊拼音、emoji 候选、中英混输、双拼（用户尚未指定开启）

## 编译

```
cd src/ImeTs
mkdir build && cd build
cmake .. -G Ninja
cmake --build .
# 产物：build/ImeTs.dll（64 位）
```

## 注册 / 回滚（谨慎）

```
src/ImeTs/register.bat      # 注册到系统输入法列表（用户级）
src/ImeTs/unregister.bat    # 反注册 / 回滚
```

> ⚠️ 只有实现成熟（至少到 Phase 3 能正常上屏）后再启用注册，避免影响系统输入。

## 关键风险

- 注册一个不完善的 TSF 服务可能让输入异常，务必用 `unregister.bat` 及时回滚。
- TSF 文本服务必须 64 位，与 ImeApp 一致。
- 多语言/候选窗与引擎的通信是后续设计重点。
