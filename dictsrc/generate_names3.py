# -*- coding: utf-8 -*-
"""生成 names3：补充人名到4倍目标(用更多名字字集, 词频更低200-240)"""
import io, re
from pypinyin import lazy_pinyin, Style

# 复用姓氏
XING = "赵钱孙李周吴郑王冯陈褚卫蒋沈韩杨朱秦尤许何吕施张孔曹严华金魏陶姜戚谢邹喻柏水窦章云苏潘葛奚范彭郎鲁韦昌马苗凤花方俞任袁柳酆鲍史唐费廉岑薛雷贺倪汤滕殷罗毕郝邬安常乐于时傅皮卞齐康伍余元卜顾孟平黄和穆萧尹姚邵湛汪祁毛禹狄米贝明臧计伏成戴谈宋茅庞熊纪舒屈项祝董梁杜阮蓝闵席季麻强贾路娄危江童颜郭梅盛林刁钟徐丘骆高夏蔡田樊胡凌霍虞万支柯昝管卢莫经房裘缪干解应宗丁宣贲邓郁单杭洪包诸左石崔吉钮龚程嵇邢滑裴陆荣翁荀羊於惠甄麴家封芮羿储靳汲邴糜松井段富巫乌焦巴弓牧隗山谷车侯宓蓬全郗班仰秋仲伊宫宁仇栾暴甘斜厉戎祖武符刘景詹束龙叶幸司韶郜黎蓟薄印宿白怀蒲邰从鄂索咸籍赖卓蔺屠蒙池乔阴郁胥能苍双闻莘党翟谭贡劳逄姬申扶堵冉宰郦雍却璩桑桂濮牛寿通边扈燕冀郏浦尚农温别庄晏柴瞿阎充慕连茹习宦艾鱼容向古易慎戈廖庾终暨居衡步都耿满弘匡国文寇广禄阙东欧殳沃利蔚越夔隆师巩厍聂晁勾敖融冷訾辛阚那简饶空曾毋沙乜养鞠须丰巢关蒯相查后荆红游竺权逯盖益桓公包".strip()

DAN3 = "建华国庆海峰建军志刚志强文军卫东学军建华春华红兵国民海涛家伟晓东志明云龙建国保华德明永强春生建军志坚志林晓峰东升进生建民建华亚萍晓红金凤春兰玉珍丽华秀英雪梅彩云秀珍风英月英雪英淑兰春梅秀荣桂珍凤英秀兰玉梅淑珍凤英".strip()

ZI3 = "建国家国强志强建国庆海峰建军志刚文军卫东学军建华春华红兵国民海涛家伟晓东志明云龙建国保华德明永强春生建军志坚志林晓峰东升进生建民建华亚萍晓红金凤春兰玉珍丽华秀英雪梅彩云秀珍风英月英雪英淑兰春梅秀荣桂珍凤英秀兰玉梅淑珍凤英美琳美珍红霞红梅秀云春燕丽春玉兰秀芳彩凤玉凤秀凤玉琴凤琴红英丽英玉英春英晓琴淑琴玉华春华秀华桂华香兰红芳玉芳兰芳秀娟玉娟春娟秀芬玉芬春芬红芬丽芬秀梅丽梅玉梅春梅红梅".strip()

def py(w):
    return "".join(lazy_pinyin(w, style=Style.NORMAL))

seen = set()
lines = []
for x in XING:
    for m in DAN3:
        n = x + m
        if n in seen: continue
        seen.add(n)
        p = py(n)
        if p and re.fullmatch(r'[a-z]+', p):
            lines.append((p, n, 200))
for x in XING:
    for m in ZI3:
        n = x + m
        if n in seen: continue
        seen.add(n)
        p = py(n)
        if p and re.fullmatch(r'[a-z]+', p):
            lines.append((p, n, 200))

with io.open(r"C:\Users\Administrator\Desktop\MyIME\dictsrc\names3.tsv", "w", encoding="utf-8") as fh:
    for p, n, f in lines:
        fh.write(f"{p}\t{n}\t{f}\n")
print("names3 生成", len(lines))
