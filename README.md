# MyIME

A lightweight, privacy-first pinyin input method (IME) for Windows, written in C# and C++.

![MyIME logo](logo.png)

## Features

- Pinyin input with word-frequency ranking, polyphone disambiguation, and cold-start phrase prediction
- Fuzzy pinyin: `zh/z`, `n/l`, `in/ing` and more
- Jianpin (initial-letter abbreviation): `bj` → 北京, `zg` → 中国
- Shuangpin (double pinyin): Xiaohe / Microsoft / Sogou / Ziranma schemes
- Smart Chinese-English mixed input: `wozaixiepython` → 我在写 python
- Skinnable candidate window: light/dark palettes, blue/purple/green accent themes, custom image skins
- Privacy: fully local-only mode with zero network requests
- Experimental TSF system-level input integration (off by default — high risk)
- Low-level keyboard hook for candidate selection
- "Armor" system: crash/deadlock protection, sandbox (AppContainer) named-pipe penetration, engine watchdog — see [ARMOR.md](ARMOR.md)

## Architecture

| Module  | Path              | Language / Stack        | Role                                    |
|---------|-------------------|-------------------------|-----------------------------------------|
| ImeApp  | `src/ImeApp`      | C# / WPF (.NET 11)      | Settings UI, engine process             |
| ImeCore | `src/ImeCore`     | C# (.NET 11)            | Candidate window, Rime bridge, named-pipe server |
| ImeTs   | `src/ImeTs`       | C++17 (TSF)             | Text Services Framework text service (`MyIMETs.dll`) |
| ImeHook | `src/ImeHook`     | C (Win32)               | Low-level keyboard hook (`ImeHook.dll`) |

The input core is **librime** (the engine behind Rime / 小狼毫), vendored in `third_party/rime`.
MyIME does not implement pinyin itself; it owns the window, the settings and the TSF/hook plumbing,
and hands every keystroke to librime through `ImeCore/Rime/RimeApi.cs` (a table-index P/Invoke over
`rime_get_api()`) and `RimeEngine.cs`. Schemas and dictionaries live in `third_party/rime/data`
(copied to `rime-data/` next to the executable); compiled data and the user dictionary go to
`%APPDATA%\MyIME\rime`.

Settings are stored in `%APPDATA%\MyIME\settings.ini`. **MyIME writes nothing to the registry**:
no `HKCU\Software\MyIME` key, no Run entry (auto-start uses a shortcut in the Startup folder),
and neither the TSF service nor its CLSID is registered unless you run the scripts yourself.

Typing behaviour worth knowing:

- 简拼 works (`bj` → 北京, `jt` → 今天), driven by `speller/algebra` in the schema.
- Candidate picks are reported back with `select_candidate`, so librime's user dictionary learns.
- `Enter` commits the raw Latin string (Microsoft Pinyin's behaviour for mixed input); `Esc` clears.
- Whole-sentence conversion is scored by a statistical language model (`librime-octagram` plus a
  `.gram` n-gram model), see [Language model](#language-model).

Cloud whole-sentence suggestion (optional): put `DeepSeekKey=sk-...` in the same `settings.ini`.
It is called only for compositions of 6+ letters, at most once per 700 ms, and cached, so a
normal typing session costs a fraction of a cent. Without a key MyIME never touches the network.

## Language model

The stock `script_translator` ranks sentence candidates by how well the pieces sit in the
dictionary, which makes it prefer few, long words over the right ones. Microsoft Pinyin instead
decodes with a trigram language model over a word lattice (Chen & Lee, *A New Statistical Approach
to Chinese Pinyin Input*, ACL 2000 — the MSRA paper behind 微软拼音). Rime ships the same idea as
the `octagram` plugin: a pre-trained n-gram model re-scores the translator's candidate lattice.

`rime.dll` 1.18.0 already contains `octagram`, so no custom librime build is needed. What is needed
is the model file, which is a 366 MB binary asset and therefore **not in git**:

```
pwsh -File tools/fetch-gram.ps1
```

That puts `wanxiang-lts-zh-hans.gram` into `%APPDATA%\MyIME\rime` (idempotent; re-run it after a
reinstall). The schema turns it on with `translator/contextual_suggestions: true` plus a `grammar:`
block; delete `%APPDATA%\MyIME\rime\build` afterwards so the deployer picks the schema up.

Measured on this machine through the engine pipe, `contextual_suggestions` off vs on:

| Input | Without model | With model |
|---|---|---|
| `jianjiandejiubuzaiyile` | 渐渐地就**不再一乐** | 渐渐地就**不在意了** |
| `mingtianwomenyiqiqukanbingba` | 明天我们一起去看**并把** | 明天我们一起去看**病吧** |
| `wozuijinzaixuexiyuyanmoxing` | 我最近**再**学习语言模型 | 我最近**在**学习语言模型 |
| `woshiyigezhongguoren` | 我是一个中国人 | 我是一个中国人 |
| `tashuozhegebanfatinghaoyong` | 他说这个办法挺好用 | 他说这个办法挺好用 |

Known limitation: the model was trained against the 万象 dictionary, while MyIME imports 雾凇
词库. Words that the model has never seen get no collocation credit, and because
`script_translator` charges per word it can still lose to a longer split of the same length —
`zhegeshurufatinghaoyong` decodes to 这个输入法庭好用, with the intended 这个输入法挺好用 only in
second place. Fixing this class of error needs either a matching dictionary or a re-ranking pass,
not a parameter tweak; `collocation_min_length` and `non_collocation_penalty` were both tried and
changed nothing.


Components communicate over a named pipe: `ImeTs` (running inside the host process) talks to the `ImeCore` engine (hosted in `ImeApp.exe`). The pipe's DACL explicitly grants access to AppContainer packages so the candidate window works inside sandboxed browsers such as Edge and Chrome.

## Build

Prerequisites: Windows 10/11 x64, .NET SDK 11, CMake ≥ 3.10, Ninja, and either MSVC Build Tools 2022 or MSYS2/MinGW-w64.

C# components:

```
dotnet build src/ImeApp/ImeApp.csproj -c Release
```

Native components (Ninja example; both MSVC and MinGW work):

```
cmake -S src/ImeTs   -B build_mingw -G Ninja -DCMAKE_BUILD_TYPE=Release
cmake -S src/ImeHook -B build_mingw_hook -G Ninja -DCMAKE_BUILD_TYPE=Release
cmake --build build_mingw
cmake --build build_mingw_hook
```

Outputs land in `build/`: `MyIMETs.dll` and `ImeHook.dll`.

Dictionaries are plain Rime YAML under `third_party/rime/data` (`myime_pinyin.schema.yaml`,
`myime_pinyin.dict.yaml`). Edit them there, delete `%APPDATA%\MyIME\rime\build` to force a
redeploy, and the next launch recompiles the table with librime's own deployer.

The grammar model is not part of the build: run `tools/fetch-gram.ps1` once to install
`wanxiang-lts-zh-hans.gram` into `%APPDATA%\MyIME\rime`. Without it the schema still loads, the
sentence scoring just falls back to dictionary order.

TSF registration (optional, experimental): run `src/ImeTs/register.bat` as Administrator, and `src/ImeTs/unregister.bat` to remove.

## Tests

- C++ (CTest targets): `CandidateTests`, `ComposerTests`, `PipeTests`, `PipeFaultTests`, `TsfHostTests`, `CandidateWindowTests`, `Phase5Tests`

The former C# engine regression suites (`tests/ImeCore.Tests`, `tests/EngTest`) targeted the
hand-written `PinyinEngine` and were removed together with it; the equivalent coverage now runs
against librime through the named pipe.
- `tests/TestTsfIME.cpp`: manual end-to-end TSF probe

## License

MIT — see [LICENSE](LICENSE).

## Disclaimer

The TSF integration is experimental and interacts with the system at a low level. Use at your own risk; keep it disabled unless you understand the implications.
