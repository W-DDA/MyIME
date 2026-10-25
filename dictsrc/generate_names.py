# -*- coding: utf-8 -*-
"""生成常用人名词库（搜狗/微软输入法均有大规模人名）：常见姓 x 常见名 组合"""
import io, re
from pypinyin import lazy_pinyin, Style

XING = "赵钱孙李周吴郑王冯陈褚卫蒋沈韩杨朱秦尤许何吕施张孔曹严华金魏陶姜戚谢邹喻柏水窦章云苏潘葛奚范彭郎鲁韦昌马苗凤花方俞任袁柳酆鲍史唐费廉岑薛雷贺倪汤滕殷罗毕郝邬安常乐于时傅皮卞齐康伍余元卜顾孟平黄和穆萧尹姚邵湛汪祁毛禹狄米贝明臧计伏成戴谈宋茅庞熊纪舒屈项祝董梁杜阮蓝闵席季麻强贾路娄危江童颜郭梅盛林刁钟徐丘骆高夏蔡田樊胡凌霍虞万支柯昝管卢莫经房裘缪干解应宗丁宣贲邓郁单杭洪包诸左石崔吉钮龚程嵇邢滑裴陆荣翁荀羊於惠甄麴家封芮羿储靳汲邴糜松井段富巫乌焦巴弓牧隗山谷车侯宓蓬全郗班仰秋仲伊宫宁仇栾暴甘斜厉戎祖武符刘景詹束龙叶幸司韶郜黎蓟薄印宿白怀蒲邰从鄂索咸籍赖卓蔺屠蒙池乔阴郁胥能苍双闻莘党翟谭贡劳逄姬申扶堵冉宰郦雍却璩桑桂濮牛寿通边扈燕冀郏浦尚农温别庄晏柴瞿阎充慕连茹习宦艾鱼容向古易慎戈廖庾终暨居衡步都耿满弘匡国文寇广禄阙东欧殳沃利蔚越夔隆师巩厍聂晁勾敖融冷訾辛阚那简饶空曾毋沙乜养鞠须丰巢关蒯相查后荆红游竺权逯盖益桓公".strip()

DAN = "伟芳娜敏静丽强磊军洋勇艳杰娟涛明超秀霞平刚桂鑫鹏华飞雪梅晨宇浩然子涵梓萱欣怡雨桐俊杰诗涵宇轩嘉怡思远泽楷雅婷嘉懿梓涵睿哲艺涵若曦泽宇瑾瑜晨曦皓轩烨磊欣妍建辉秀兰玉梅淑珍凤英建华国庆志强建国桂兰桂芳丽丽婷婷婷婷静静玲玲瑞雪".strip()

# 生成常见双字名：高频名用字
ZI = "伟芳娜敏静丽强磊军洋勇艳杰娟涛明超秀霞平刚桂鑫鹏华飞雪梅晨晨晓晓东东甜甜晶晶鑫鑫浩然子涵梓萱欣怡雨桐俊杰诗涵宇轩嘉怡思远泽楷雅婷艺涵若曦皓轩烨磊欣妍雨欣梦琪思颖晓燕淑珍凤英志强建国国强海燕红梅丽娜雪梅秀兰桂兰丹丹丽丽婷婷静静玲玲美美".strip()

def py(w):
    return "".join(lazy_pinyin(w, style=Style.NORMAL))

lines = []
seen = set()
# 单字名
for x in XING:
    for m in DAN:
        n = x + m
        if len(n) < 2: continue
        if n in seen: continue
        seen.add(n)
        p = py(n)
        if p and re.fullmatch(r'[a-z]+', p):
            lines.append(f"{p}\t{n}\t500")
# 双字名
for x in XING:
    for m in [ZI[i:i+2] for i in range(0, len(ZI)-1, 2)]:
        if not re.fullmatch(r'[\u4e00-\u9fff]+', m): continue
        n = x + m
        if len(n) < 3: continue
        if n in seen: continue
        seen.add(n)
        p = py(n)
        if p and re.fullmatch(r'[a-z]+', p):
            lines.append(f"{p}\t{n}\t400")

with io.open(r"C:\Users\Administrator\Desktop\MyIME\dictsrc\names.tsv", "w", encoding="utf-8") as f:
    f.write("\n".join(lines))

print("生成人名词条", len(lines), "唯一", len(seen))
