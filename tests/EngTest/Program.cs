using System;
using System.Diagnostics;
using System.IO;
using ImeCore.Engine;

Console.OutputEncoding = System.Text.Encoding.UTF8;

var dictPath = @"C:\Users\Administrator\Desktop\MyIME\src\ImeApp\dict.txt";
var sw = Stopwatch.StartNew();
var e = new PinyinEngine();
e.LoadDict(dictPath);
sw.Stop();
Console.WriteLine($"加载词库 {sw.ElapsedMilliseconds}ms 文件 {new FileInfo(dictPath).Length/1e6:F1}MB");
Console.WriteLine($"内存 {GC.GetTotalMemory(true)/1e6:F0}MB");

// Per-query latency (includes prefix prediction, mimics real keystrokes)
void Bench(string py)
{
    var s = Stopwatch.StartNew();
    for (int i = 0; i < 20; i++) e.GetCandidatesFor(py);
    s.Stop();
    Console.WriteLine($"[耗时] {py} 平均 {(double)s.ElapsedMilliseconds/20:F1}ms");
}
Bench("m");
Bench("x");
Bench("nihao");
Bench("shi");
Bench("wang");

void Show(string py, string label)
{
    var c = e.GetCandidatesFor(py);
    var top = c.Count > 0 ? string.Join("/", c.GetRange(0, Math.Min(6, c.Count))) : "(空)";
    Console.WriteLine($"[{label}] {py} => {top}");
}

Console.WriteLine("== 候选抽查 ==");
Show("shi", "常用词");
Show("nihao", "常用词");
Show("chongqing", "多音字地名");
Show("zhongliang", "多音字");
Show("liwei", "人名");
Show("wangfang", "人名");
Show("banquan", "THUOCL法律");
Show("zhengquan", "THUOCL");
Show("yijianyixing", "成语");
Show("qianfangbaiji", "成语");
Show("zongguo", "智能纠错");
Show("arigatou", "日文混输");
var dCand = e.GetCandidatesFor("d");
Console.WriteLine($"[单字母] d 候选数 => {dCand.Count} / 前6: {(dCand.Count>0?string.Join("/", dCand.GetRange(0,Math.Min(6,dCand.Count))):"(空)")}");
var daCand = e.GetCandidatesFor("da");
Console.WriteLine($"[双字母] da 候选前6 => {(daCand.Count>0?string.Join("/", daCand.GetRange(0,Math.Min(6,daCand.Count))):"(空)")} / 总数 {daCand.Count}");

Console.WriteLine("== 简拼开关（bj->北京） ==");
var bjOn = e.GetCandidatesFor("bj");
Console.WriteLine($"[简拼·开] bj => {(bjOn.Count>0?string.Join("/", bjOn.GetRange(0,Math.Min(3,bjOn.Count))):"(空)")}");
e.JianpinEnabled = false;
var bjOff = e.GetCandidatesFor("bj");
Console.WriteLine($"[简拼·关] bj => {(bjOff.Count>0?string.Join("/", bjOff.GetRange(0,Math.Min(3,bjOff.Count))):"(空)")}（应无北京）");
e.JianpinEnabled = true;

Console.WriteLine("== 第二战：语句级 Viterbi 二元 ==");
Console.WriteLine("[整句前] woaibeijingtiananmen =>");
foreach (var c in e.GetCandidatesFor("woaibeijingtiananmen").GetRange(0, Math.Min(4, e.GetCandidatesFor("woaibeijingtiananmen").Count)))
    Console.WriteLine($"  {c}");
// Learn the "Beijing -> Tiananmen" bigram association (pinyin beijing -> tiananmen)
e.ReportCommit("北京");
e.ReportCommit("天安门");
Console.WriteLine("[学二元'北京->天安门'后] 同上 =>");
foreach (var c in e.GetCandidatesFor("woaibeijingtiananmen").GetRange(0, Math.Min(4, e.GetCandidatesFor("woaibeijingtiananmen").Count)))
    Console.WriteLine($"  {c}");

Console.WriteLine("== 更长整句（20+ 字母，变体增强） ==");
var longSen = e.GetCandidatesFor("woxiangqubeijingdaxuexuexijisuanji");
Console.WriteLine("[长整句] woxiangqubeijingdaxuexuexijisuanji 前4 =>");
foreach (var c in longSen.GetRange(0, Math.Min(4, longSen.Count)))
    Console.WriteLine($"  {c}");

Console.WriteLine("== 三新功能验证 ==");

// Domain adaptation: in a programming context, bianliang should yield the coding sense,
// not the homophone
var blBefore = string.Join("/", e.GetCandidatesFor("bianliang").GetRange(0, Math.Min(4, e.GetCandidatesFor("bianliang").Count)));
Console.WriteLine($"[领域] bianliang(普通) => {blBefore}");
e.ReportCommit("python");
var blAfter = string.Join("/", e.GetCandidatesFor("bianliang").GetRange(0, Math.Min(4, e.GetCandidatesFor("bianliang").Count)));
Console.WriteLine($"[领域] python上下文后 bianliang => {blAfter}");

// Chinese-English spacing: inline English candidates get a leading space (separated from Chinese)
var eng = e.GetCandidatesFor("python");
Console.WriteLine("[空格] python 英文内联首候选 => " + (eng.Count > 0 ? "\"" + eng[0] + "\"" : "(空)"));

// Forgetting curve: UserDict tracks counts + timestamps (Learn persists; GetLearned ranks by them)
var tempDict = Path.Combine(Path.GetTempPath(), "MyIME_ud_" + Guid.NewGuid().ToString("N") + ".json");
var ud = new UserDict(tempDict);
ud.Learn("ceshi", "测试词A");
ud.Learn("ceshi", "测试词A");
ud.Learn("ceshi", "测试词B");
Console.WriteLine("[遗忘] UserDict GetLearned(ceshi) => " + string.Join("/", ud.GetLearned("ceshi")));
Console.WriteLine("[遗忘] GetLearnedPrefix(c) => " + string.Join("/", ud.GetLearnedPrefix("c")));

Console.WriteLine("== 四新功能验证（动态词频/拼音图/本地备份） ==");

// Dynamic word frequency: bind a standalone UserDict into the engine so learned words
// join the candidates (high priority)
ud.Learn("zhangjiang", "张江");
ud.Learn("zhangjiang", "张江");
e.SetLearnedProvider(py => ud.GetLearned(py));
var zjU = e.GetCandidatesFor("zhangjiang");
Console.WriteLine("[动态词频] 学张江后 zhangjiang => " + (zjU.Count > 0 ? string.Join("/", zjU.GetRange(0, Math.Min(6, zjU.Count))) : "(空)"));

// Pinyin-graph correction: changjiang's primary reading should surface, and the polyphone
// variant zhangjiang should also merge in (if the lexicon has the matching word)
var cj = e.GetCandidatesFor("changjiang");
Console.WriteLine("[拼音图] changjiang => " + (cj.Count > 0 ? string.Join("/", cj.GetRange(0, Math.Min(8, cj.Count))) : "(空)"));

// Local backup: Export/Import round-trip (incremental merge, no loss, counts summed)
var bakFile = Path.Combine(Path.GetTempPath(), "MyIME_bak_" + Guid.NewGuid().ToString("N") + ".json");
ud.Export(bakFile);
var ud2 = new UserDict(Path.Combine(Path.GetTempPath(), "MyIME_ud2_" + Guid.NewGuid().ToString("N") + ".json"));
ud2.Learn("ceshi", "测试词C");
ud2.Import(bakFile);
Console.WriteLine("[备份] 导出后导入(增量) ceshi => " + string.Join("/", ud2.GetLearned("ceshi")));
Console.WriteLine("[备份] 导出文件存在 => " + File.Exists(bakFile));
try { File.Delete(bakFile); } catch { }
