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
| ImeCore | `src/ImeCore`     | C# (.NET 11)            | Pinyin engine, dictionary compiler, named-pipe server |
| ImeTs   | `src/ImeTs`       | C++17 (TSF)             | Text Services Framework text service (`MyIMETs.dll`) |
| ImeHook | `src/ImeHook`     | C (Win32)               | Low-level keyboard hook (`ImeHook.dll`) |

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

Dictionary: the pinyin dictionary files (`src/ImeApp/dict.txt`, `emoji.txt`) are generated from the corpora in `dictsrc/` (THUOCL, CC-CEDICT, name lists, etc.) using the Python scripts there (requires `pypinyin`). Run `dictsrc/build_full_dict.py` before the first build.

TSF registration (optional, experimental): run `src/ImeTs/register.bat` as Administrator, and `src/ImeTs/unregister.bat` to remove.

## Tests

- C#: `tests/ImeCore.Tests`, `tests/EngTest`
- C++ (CTest targets): `CandidateTests`, `ComposerTests`, `PipeTests`, `PipeFaultTests`, `TsfHostTests`, `CandidateWindowTests`, `Phase5Tests`
- `tests/TestTsfIME.cpp`: manual end-to-end TSF probe

## License

MIT — see [LICENSE](LICENSE).

## Disclaimer

The TSF integration is experimental and interacts with the system at a low level. Use at your own risk; keep it disabled unless you understand the implications.
