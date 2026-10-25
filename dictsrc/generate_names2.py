# -*- coding: utf-8 -*-
"""扩大人名词库：更大名字字集 x 姓，生成额外人名到 names2.tsv（补足4倍缺口）"""
import io, re
from pypinyin import lazy_pinyin, Style

XING = "赵钱孙李周吴郑王冯陈褚卫蒋沈韩杨朱秦尤许何吕施张孔曹严华金魏陶姜戚谢邹喻柏水窦章云苏潘葛奚范彭郎鲁韦昌马苗凤花方俞任袁柳酆鲍史唐费廉岑薛雷贺倪汤滕殷罗毕郝邬安常乐于时傅皮卞齐康伍余元卜顾孟平黄和穆萧尹姚邵湛汪祁毛禹狄米贝明臧计伏成戴谈宋茅庞熊纪舒屈项祝董梁杜阮蓝闵席季麻强贾路娄危江童颜郭梅盛林刁钟徐丘骆高夏蔡田樊胡凌霍虞万支柯昝管卢莫经房裘缪干解应宗丁宣贲邓郁单杭洪包诸左石崔吉钮龚程嵇邢滑裴陆荣翁荀羊於惠甄麴家封芮羿储靳汲邴糜松井段富巫乌焦巴弓牧隗山谷车侯宓蓬全郗班仰秋仲伊宫宁仇栾暴甘斜厉戎祖武符刘景詹束龙叶幸司韶郜黎蓟薄印宿白怀蒲邰从鄂索咸籍赖卓蔺屠蒙池乔阴郁胥能苍双闻莘党翟谭贡劳逄姬申扶堵冉宰郦雍却璩桑桂濮牛寿通边扈燕冀郏浦尚农温别庄晏柴瞿阎充慕连茹习宦艾鱼容向古易慎戈廖庾终暨居衡步都耿满弘匡国文寇广禄阙东欧殳沃利蔚越夔隆师巩厍聂晁勾敖融冷訾辛阚那简饶空曾毋沙乜养鞠须丰巢关蒯相查后荆红游竺权逯盖益桓公包".strip()

# 单字名用字（常见名，150字）
DAN = "伟芳娜敏静丽强磊军洋勇艳杰娟涛明超秀霞平刚桂鑫鹏华飞雪梅晨宇博彬辉健俊帆旭东晨晖子豪浩明睿哲昊宇嘉诚家豪志豪俊熙皓天铭轩梓豪乐怡昕怡念慈安琪悦彤思彤雨嘉子萱曼妮欣妍悦儿慧敏慧妍玉婷文静雅雯语彤雨璇佳瑶娅楠梦洁梦婷昕玥芮琳芷涵梓晴欣悦怡然晓彤紫萱芷若悦然诗韵书瑶思琪紫嫣梦瑶婉婷婉柔可欣可馨语嫣".strip()

# 双字名（常见，300个）
ZI = "浩然子涵梓萱欣怡雨桐俊杰诗涵宇轩嘉怡思远泽楷雅婷艺涵若曦皓轩烨磊欣妍雨欣梦琪思颖晓燕淑珍凤英志强建国国强海燕红梅丽娜雪梅秀兰桂兰丹丹丽丽婷婷静静玲玲美美浩然子涵梓萱欣怡雨桐俊杰诗涵宇轩嘉怡思远泽楷雅婷艺涵若曦皓轩烨磊欣妍雨欣梦琪思颖晓燕淑珍凤英志强建国国强海燕红梅丽娜雪梅秀兰桂兰丹丹丽丽婷婷静静玲玲美美正楷梓翔一帆航宇哲瀚博文彬蔚浩瀚煜祺熠桐楷瑞铭泽睿渊天翊锦程楷杰宇达嘉树鹏程泽洋思远弘文承安承业文轩柏豪泽林泽恩昌翰昊苍英杰煜城景行骏豪俊驰雨泽烨华子轩弘毅明杰弘文伟泽哲彦俊郎天宇鹏涛昊然杰儒浩然峻熙子骞天磊越彬锦昊永志永嘉子默明煦谨辰风信".strip()

def py(w):
    return "".join(lazy_pinyin(w, style=Style.NORMAL))

def xing_set():
    return XING

seen = set()
lines = []
# 单字名：500姓 x 单字
for x in xing_set():
    for m in DAN:
        n = x + m
        if n in seen: continue
        seen.add(n)
        p = py(n)
        if p and re.fullmatch(r'[a-z]+', p):
            lines.append((p, n, 300))
# 双字名：500姓 x 双字名
for x in xing_set():
    for m in ZI:
        n = x + m
        if n in seen: continue
        seen.add(n)
        p = py(n)
        if p and re.fullmatch(r'[a-z]+', p):
            lines.append((p, n, 250))

# 排序去重写入
seen_pw = set()
uniq = []
for p, n, f in lines:
    if (p, n) in seen_pw: continue
    seen_pw.add((p, n))
    uniq.append((p, n, f))

with io.open(r"C:\Users\Administrator\Desktop\MyIME\dictsrc\names2.tsv", "w", encoding="utf-8") as fh:
    for p, n, f in uniq:
        fh.write(f"{p}\t{n}\t{f}\n")

print("names2 生成", len(uniq))
