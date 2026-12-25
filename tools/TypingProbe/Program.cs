using System;
using ImeCore.Engine;

// 逐层打印打字模型的判定过程，用来定位"为什么没纠正"。
// 不启动 rime，只验证音节表 + 候选生成这两步。

string dict = @"C:\Users\Administrator\Desktop\MyIME\third_party\rime\data\cn_dicts\base.dict.yaml";
string cache = @"C:\Users\Administrator\AppData\Roaming\MyIME\syllables.txt";

PinyinSyllables.Load(dict, cache);
Console.WriteLine($"Ready={PinyinSyllables.Ready}  音节数={PinyinSyllables.Count}");
Console.WriteLine();

foreach (var s in new[] { "nihap", "nihao", "woxaizhongguo", "woaizhongguo", "zhongguo", "hello", "ma", "ios" })
    Console.WriteLine($"  {s,-16} coverage={PinyinSyllables.Coverage(s):F2}  full={PinyinSyllables.IsFullPinyin(s)}");

Console.WriteLine();
Console.WriteLine("=== TypingModel.Propose(\"nihap\", 24) ===");
foreach (var c in TypingModel.Propose("nihap", 24))
    Console.WriteLine($"  cost={c.Cost:F1}  {c.Input,-12} full={PinyinSyllables.IsFullPinyin(c.Input)}");

Console.WriteLine();
Console.WriteLine("=== TypingModel.Propose(\"woxaizhongguo\", 24) ===");
foreach (var c in TypingModel.Propose("woxaizhongguo", 24))
    Console.WriteLine($"  cost={c.Cost:F1}  {c.Input,-18} full={PinyinSyllables.IsFullPinyin(c.Input)}");
