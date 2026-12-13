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

Cloud whole-sentence suggestion (optional): put `DeepSeekKey=sk-...` in the same `settings.ini`.
It is called only for compositions of 6+ letters, at most once per 700 ms, and cached, so a
normal typing session costs a fraction of a cent. Without a key MyIME never touches the network.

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
