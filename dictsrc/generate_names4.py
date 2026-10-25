# -*- coding: utf-8 -*-
"""names4：更大名字字集，生成更多人名到 names4.tsv"""
import io, re
from pypinyin import lazy_pinyin, Style

XING = "赵钱孙李周吴郑王冯陈褚卫蒋沈韩杨朱秦尤许何吕施张孔曹严华金魏陶姜戚谢邹喻柏水窦章云苏潘葛奚范彭郎鲁韦昌马苗凤花方俞任袁柳酆鲍史唐费廉岑薛雷贺倪汤滕殷罗毕郝邬安常乐于时傅皮卞齐康伍余元卜顾孟平黄和穆萧尹姚邵湛汪祁毛禹狄米贝明臧计伏成戴谈宋茅庞熊纪舒屈项祝董梁杜阮蓝闵席季麻强贾路娄危江童颜郭梅盛林刁钟徐丘骆高夏蔡田樊胡凌霍虞万支柯昝管卢莫经房裘缪干解应宗丁宣贲邓郁单杭洪包诸左石崔吉钮龚程嵇邢滑裴陆荣翁荀羊於惠甄麴家封芮羿储靳汲邴糜松井段富巫乌焦巴弓牧隗山谷车侯宓蓬全郗班仰秋仲伊宫宁仇栾暴甘斜厉戎祖武符刘景詹束龙叶幸司韶郜黎蓟薄印宿白怀蒲邰从鄂索咸籍赖卓蔺屠蒙池乔阴郁胥能苍双闻莘党翟谭贡劳逄姬申扶堵冉宰郦雍却璩桑桂濮牛寿通边扈燕冀郏浦尚农温别庄晏柴瞿阎充慕连茹习宦艾鱼容向古易慎戈廖庾终暨居衡步都耿满弘匡国文寇广禄阙东欧殳沃利蔚越夔隆师巩厍聂晁勾敖融冷訾辛阚那简饶空曾毋沙乜养鞠须丰巢关蒯相查后荆红游竺权逯盖益桓公包".strip()

DAN4 = "冬梅晓梅玉梅红梅秀兰春兰桂兰香兰玉兰秀英淑英春英月英红英玉英丽英晓英秀华春华丽华玉华桂华建华志华静华秀珍玉珍淑珍凤珍彩珍冬珍丽珍晓珍秀娟玉娟春娟丽娟红娟晓娟春红晓红春燕玉燕丽燕晓燕红梅秀梅春梅丽梅玉梅雪梅红霞彩霞丽霞晓霞春霞玉霞秀云彩云丽云玉云晓云春云冬云红云金凤玉凤彩凤秀凤春凤丽凤晓凤".strip()

ZI4 = "祥瑞祥云祥龙祥福祥林祥华祥文祥武祥明祥军祥平祥安祥鹏祥飞祥海祥波祥涛建国建华国庆国平国华国栋国梁国强国军国威国辉国光国明国祥国文国武国兴国富国强华国良国胜国英国庆国珍国红国香国芳国梅国兰国娟国丽国敏国静国娜国秀国云国霞国玉国凤国春国平国军国强国志国成国才国林国森国松国柏国峰国岭国川国海国江国河国湖国波国泉国源国平国东国南国西国北国中".strip()

def py(w):
    return "".join(lazy_pinyin(w, style=Style.NORMAL))

seen = set()
lines = []
for x in XING:
    for m in DAN4:
        n = x + m
        if n in seen: continue
        seen.add(n)
        p = py(n)
        if p and re.fullmatch(r'[a-z]+', p):
            lines.append((p, n, 180))
for x in XING:
    for m in ZI4:
        n = x + m
        if n in seen: continue
        seen.add(n)
        p = py(n)
        if p and re.fullmatch(r'[a-z]+', p):
            lines.append((p, n, 180))

with io.open(r"C:\Users\Administrator\Desktop\MyIME\dictsrc\names4.tsv", "w", encoding="utf-8") as fh:
    for p, n, f in lines:
        fh.write(f"{p}\t{n}\t{f}\n")
print("names4 生成", len(lines))
