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

## Typing model

Microsoft's line of work on this (e.g. *A Unified Approach to Transliteration-based Text Input with
Online Spelling Correction*, EMNLP 2012) treats what the user typed as the intended syllable string
corrupted by an insert / delete / substitute channel, i.e. it scores `P(A|W)` on top of the language
model `P(W)`. The full model is a 2187-parameter confusion matrix and needs a C++ librime plugin.
What a schema can express is its deterministic subset — the rule-based part of that channel.
`speller/algebra` is now grouped by the same error sources the paper enumerates:

| Error source | Rules | Example |
|---|---|---|
| ü normalization | `ü→v`, `ue→ve` | `nv` → 女 |
| dialect confusion | zh/ch/sh↔z/c/s, en/eng, in/ing, n↔l | `zongguo` → 中国 |
| key-order slips | ao/oa, gn/ng, on/ong, uen/un, uei/ui, iou/iu | `zongguo` → 中国 |
| abbreviation | applied last, so it inherits every fuzzy rule above | `zg` → 中国 |

Measured: `zongguo`→中国, `cifan`→吃饭, `senme`→什么, `lihao`→你好, while the correct spellings
`zhongguo` / `chifan` / `shenme` / `nihao` still rank first. Side effect: making the fuzzy pairs
bidirectional adds a homophone as second candidate (`nihao` → 你好 | 利好), which is also what
Microsoft Pinyin does by default.

Be honest about the gap: the algebra above is a rule table, not a trained channel model. It covers
the common typing mistakes but assigns no probability to any of them.

### Online spelling correction

The rule table only catches mistakes someone thought of in advance. For the rest, `ImeCore` runs an
actual P(A|W) calculation on the C# side, since librime's plugin mechanism requires rebuilding
`rime.dll` itself:

1. **Syllable inventory** — extracted from the dictionary's own annotation column (every entry is
   `词\tzhong guo\tweight`), giving the 410 toneless Mandarin syllables. Cached to
   `%APPDATA%\MyIME\syllables.txt`; derived from the dictionary rather than hard-coded, so it follows
   the dictionary if it is swapped.
2. **Coverage** — dynamic programming over the typed string computes the longest prefix that is fully
   covered by legal syllables. `1.0` means the input is valid pinyin and is left untouched; below 1.0
   there is an unsegmentable fragment, which is the signal for a misspelling.
3. **Single-edit hypotheses** — transpose (cost 0.5), adjacent-key substitution (0.8), dropped letter
   (1.0), ordered by the error frequency the papers report (transposition most common).
4. **Verification** — a hypothesis is only accepted if it is *fully* segmentable, then Rime is asked
   what it produces; those candidates are promoted to the front.

Measured through the engine pipe:

| Input | Coverage | Result |
|---|---|---|
| `nihap` | 0.80 | **你好** first (`p`→`o`) |
| `woxaizhongguo` | 0.15 | 我下中国 first — see limitation |
| `nihao` | 1.00 | unchanged |
| `ma` | 1.00 | unchanged (Chinese wins) |
| `hello` | 0.40 | unchanged — English candidates lead, correction skipped |
| `ios` | 0.00 | unchanged — same |

Latency 3–50 ms, all inside the 100 ms budget; other queries are unaffected because the whole path
only runs when coverage < 1.

Known limitation, stated plainly: a single edit distance cannot tell "two keys transposed" from "one
key too many". For `woxaizhongguo` both explain the input, transposition has the lower cost, so
`woxiazhongguo` → 我下中国 is tried first and the intended 我爱中国 does not reach the top three.
Separating them requires a confusion matrix trained on real error logs, which this project does not
have; the cost ordering is therefore the literature's prior, not a measurement.

## User adaptation

`UserDict` persists what you actually pick to `%APPDATA%\MyIME\userdict.json` — the only user data
MyIME writes, and it is a plain file, never the registry.

- **Word frequency** per pinyin, with a forgetting curve (14-day half-life, ×3 for use within the
  same day) so stale habits fade instead of accumulating forever.
- **Misspelling memory** — if the word you commit ranked 4th or later in the list you were shown, or
  was not in it at all, the pinyin/word pair is recorded as a personal correction and pulled forward
  next time.
- **Ranking** — learned words are moved to the front of the candidate list before display.

Measured end to end by driving `@LEARN` over the pipe, exactly what the shell sends on commit:

| Step | `zhongguo` candidates |
|---|---|
| before | 中国 \| 种过 \| 中过 |
| after picking 种过 5× | **种过** \| 中国 \| 中过 |
| after restarting ImeApp | **种过** \| 中国 \| 中过 |

`userdict.json` held `"zhongguo": {"种过": 5}` at that point, and the ordering survived a full process
restart, so the learning is genuinely persistent rather than in-memory.

## Modeless English

Microsoft Pinyin lets English share the same composition with no IME-mode switch. Rime gets the same
behaviour from a second table translator over an English dictionary, competing with the pinyin
translator on the same key string; the winner is decided by `initial_quality`, which plays the role
of the paper's P(English) vs P(Chinese) comparison.

Files under `rime-data/`:

| File | Role |
|---|---|
| `melt_eng.schema.yaml` | from iDvel/rime-ice, with the three `import_preset: default` lines removed |
| `melt_eng.dict.yaml` | imports `en_dicts/en` + `en_dicts/en_ext` |
| `en_dicts/en.dict.yaml` | ~20k ordinary words (362 KB) |
| `en_dicts/en_ext.dict.yaml` | acronyms / internet words: GitHub, iOS, git, CPU (51 KB) |

The `import_preset` removal is not cosmetic: MyIME's `default.yaml` is headless and defines no
`key_binder` / `punctuator` / `recognizer` presets, so any `import_preset: default` makes the whole
schema fail to build and the dictionary never compiles. The main schema declares
`dependencies: [melt_eng]`, appends `table_translator@melt_eng` after `script_translator`, and sets
`initial_quality: 1.2` for pinyin against `1.1` for English so Chinese still wins whenever the string
is a valid pinyin word.

Measured through the engine pipe:

| Input | Top candidates |
|---|---|
| `hello` | hello \| 河南莲藕 \| 喝牛奶 |
| `apple` | apple \| apples \| applet |
| `github` | GitHub \| GitHub Pages \| GitHub Actions |
| `git` | git \| Gitea \| Gitee \| GitHub |
| `ios` | iOS |
| `linux` | Linux |
| `windows` | Windows 11 \| Windows 10 \| Windows 8 |
| `excel` | excel \| excellent \| excellence |
| `ma` | 吗 \| 马 \| 妈 — Chinese wins, as it should |
| `nihao` | 你好 — Chinese wins |
| `women` | 我们 \| 我盟 \| women |
| `iosx` (in neither table) | iosx — verbatim fallback, keys are never swallowed |

Two defects found by testing and fixed in code rather than papered over: the deployer refused
`melt_eng` until the `import_preset` references were dropped, and `GetCandidatesFor` — the pipe path
`ImeTs` uses — returned an **empty** candidate list for strings in neither dictionary, because the
verbatim fallback only existed on the live-composition path. Both now share one fallback.

Known limitation: strings of three letters or fewer whose letters are *all* valid pinyin initials get
segmented into single-letter abbreviations, and the Chinese candidates then outrank the English ones —
`cpu` → 菜谱，`mac` → 马车. This is the same short-word weakness rime-ice's author documents. It is a
segmentation-priority problem, not a missing word: `CPU` and `Mac` are both present in the tables
(`macos` → macOS works, `chatgpt` → ChatGPT works). Changing it means re-weighting abbreviation
against the English table, which trades away the accurate `ma` → 吗 behaviour.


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
