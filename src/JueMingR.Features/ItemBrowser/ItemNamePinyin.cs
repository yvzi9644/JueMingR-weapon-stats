using System;
using System.Collections.Generic;
using System.Text;
using JueMingR.Platform.ItemCatalog;

namespace JueMingR.Features.ItemBrowser
{
    // Owned by one frozen catalog. A same-language resource reload can rename
    // an existing type, so only the pronunciation table is shared across worlds.
    internal sealed class ItemNamePinyin
    {
        private static readonly Dictionary<char, string> Readings = BuildReadings();
        private readonly Dictionary<int, (string Full, string Initials)> keys =
            new Dictionary<int, (string Full, string Initials)>();
        private readonly StringBuilder full = new StringBuilder();
        private readonly StringBuilder initials = new StringBuilder();

        internal bool Matches(int type, string text)
        {
            return keys.TryGetValue(type, out var key) &&
                (key.Full.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 ||
                 key.Initials.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        internal void Add(CatalogItem item)
        {
            string name = item.Name;
            int first = 0;
            while (first < name.Length && !Readings.ContainsKey(name[first])) first++;
            if (first == name.Length) return;

            full.Clear().Append(name, 0, first);
            initials.Clear().Append(name, 0, first);
            for (int i = first; i < name.Length; i++)
            {
                string syllable;
                if (Readings.TryGetValue(name[i], out syllable))
                {
                    syllable = InContext(name, i, syllable);
                    full.Append(syllable);
                    initials.Append(syllable[0]);
                }
                else
                {
                    // Keep mixed names intact. Dropping an unknown character
                    // would create a false contiguous match across it.
                    full.Append(name[i]);
                    initials.Append(name[i]);
                }
            }
            keys.Add(item.Type, (full.ToString(), initials.ToString()));
        }

        // Prefer the item sense without expanding every combination of readings.
        private static string InContext(string name, int i, string normal)
        {
            char before = i == 0 ? '\0' : name[i - 1];
            char after = i + 1 == name.Length ? '\0' : name[i + 1];
            switch (name[i])
            {
                case '乐': if (before == '音') return "yue"; break;
                case '长': if (before == '船') return "zhang"; break;
                case '重': if (before == '二' || after == '生') return "chong"; break;
                case '弹': if (after == '簧' || after == '跳' || after == '力' || after == '射') return "tan"; break;
                case '恶': if (before == '憎') return "wu"; break;
                case '爪': if (after == '子') return "zhua"; break;
                case '角': if (after == '斗' || before == '丑') return "jue"; break;
                case '模': if (after == '具' || before == '烤') return "mu"; break;
                case '栅': if (before == '格') return "shan"; break;
            }
            return normal;
        }

        // Project-authored, toneless Mandarin readings (v for ü), grouped by
        // syllable. Coverage checked against the distinct Han characters in
        // 1.4.6.2 zh-Hans item names. No item-ID aliases or external dictionary.
        private static Dictionary<char, string> BuildReadings()
        {
            const string data =
                "a 阿|ai 哀埃爱矮|an 安暗桉鞍黯|ao 奥翱|ba 八叭吧巴把钯|bai 拜摆白|ban 伴办扳拌斑板瓣|" +
                "bang 帮棒膀|bao 保包堡孢宝报暴爆胞豹|bei 北卑备悲杯碑背蓓被贝|ben 本|beng 泵绷蹦|bi 壁币比毕臂鄙闭鼻|" +
                "bian 便变蝙边鞭|biao 标表镖|bie 别|bing 兵冰并病饼|bo 伯剥博帛拨播波玻舶菠薄铂驳|bu 不卜布怖捕步部|" +
                "cai 彩材|can 参残餐|cang 苍|cao 操槽糙草|ce 测|ceng 层|cha 叉察差茶|chai 柴|" +
                "chan 缠铲|chang 常长|chao 巢朝潮炒超|che 车|chen 尘晨沉衬|cheng 城橙程诚|chi 吃尺斥池炽笞翅齿|" +
                "chong 充冲宠虫|chou 丑仇绸臭|chu 储出初厨处触除雏|chuan 串传川穿船|chuang 创床疮窗|chui 吹垂槌锤|" +
                "chun 春纯|chuo 戳|ci 刺次此瓷磁茨赐|cong 丛囱|cu 粗醋|cui 催淬翠脆|cun 存村|cuo 错|" +
                "da 大打达|dai 代呆带袋|dan 丹弹旦淡蛋诞|dang 荡铛|dao 倒刀导捣盗稻道|de 德的|deng 凳灯等|" +
                "di 地帝底弟滴笛蒂谛迪|dian 典垫殿点电|diao 吊钓雕鲷|die 叠碟蝶|ding 丁定钉锭顶|dong 冬冻动洞|" +
                "dou 兜斗|du 度毒渡独|duan 断短|dui 堆对队|dun 沌炖盾|duo 堕多夺朵舵|e 恶蛾颚饿鳄鹅|en 恩|" +
                "er 二儿尔耳饵|fa 发法|fan 反帆犯翻贩返|fang 坊放方防|fei 啡绯翡肥菲非飞|fen 分愤粉|feng 凤疯蜂锋风|" +
                "fu 伏复夫弗斧服浮父福符肤腐腹芙蝠负附|gai 改盖|gan 干感杆橄竿|gang 刚岗缸钢|gao 糕镐高|ge 个割哥格歌革鸽|" +
                "gei 给|gen 根跟|gong 公共工弓恭蚣|gou 狗篝钩|gu 古咕固故菇蛊谷钴骨鼓|gua 挂瓜|guai 怪|" +
                "guan 关冠官棺灌管罐观|guang 光广|gui 晷瑰诡轨鬼龟|gun 棍滚|guo 国果过锅|hai 孩害氦海骸|" +
                "han 喊寒汉焊罕|hao 号好|he 何合和核河盒荷褐赫颌|hei 黑|heng 恒衡|hong 宏烘红虹|hou 候厚后逅|" +
                "hu 呼壶弧户护湖狐琥瑚胡虎蝴|hua 划化华滑画花话|huan 唤幻环|huang 凰慌皇磺簧黄|hui 会喙回徽恢惠慧挥毁灰茴辉|" +
                "hun 婚混魂|huo 伙惑或活火祸获霍|ji 击剂吉圾基姬季寂屐戟技机极棘激犄疾祭稽级纪肌脊计辑集鸡|jia 假加夹家架枷甲痂茄蛱|" +
                "jian 件剑剪坚尖建渐煎简箭肩腱见践间|jiang 僵匠奖姜浆降鳉|jiao 交叫搅教椒焦礁绞胶脚蕉角|jie 戒截捷接杰界结羯节解|" +
                "jin 尽巾浸烬禁紧进金锦|jing 京净境惊晶睛竞精经胫茎荆警镜阱静颈鲸|jiu 九就救旧酒|ju 俱具剧咀局巨惧据狙聚菊距锯|juan 卷|" +
                "jue 嚼掘爵绝蕨觉|jun 军菌|ka 卡咖喀|kai 开铠|kan 勘坎看砍|kao 烤考铐靠|ke 克可壳客氪瞌科|" +
                "ken 肯|kong 恐控空|kou 口扣|ku 库枯苦裤酷骷|kuai 块快|kuan 宽|kuang 框狂矿|kui 盔葵馈|" +
                "kun 困|kuo 扩阔|la 啦喇垃拉蜡辣邋|lai 来莱|lan 兰婪拦栏榄蓝褴|lang 朗浪狼郎|lao 牢老酪|" +
                "le 乐了|lei 泪肋蕾雷|leng 冷棱|li 丽利力李栗沥狸理璃礼离笠粒蛎里雳鲤|lian 炼练联脸连链镰|liang 两亮梁量|" +
                "liao 料獠疗镣|lie 列咧烈猎裂|lin 林淋鳞|ling 岭灵蛉铃领|liu 六柳榴流溜留硫鎏|long 笼隆龙|lou 髅|" +
                "lu 噜戮炉芦陆露鲁鲈鹿|luan 乱卵|lun 伦轮|luo 洛罗萝落螺逻|lv 履旅榈绿褛|lve 掠|ma 玛码马|" +
                "mai 脉迈麦|man 满漫鳗|mang 芒|mao 帽毛猫矛铆锚|me 么|mei 每煤玫眉美霉魅|men 们门|" +
                "meng 梦檬猛萌蒙蜢|mi 咪密弥秘米蜜迷|mian 棉绵面|miao 庙瞄秒苗|mie 灭|min 敏民黾|ming 冥命明鸣|" +
                "mo 墨摩模漠磨莫蘑魔默|mou 某|mu 墓姆幕暮木母牡目|na 呐娜纳|nai 乃奶氖耐|nan 南男|nang 囊|" +
                "nao 瑙脑闹|nen 嫩|neng 能|ni 你呢尼泥逆霓|nian 念粘黏|niang 娘|niao 鸟|nie 孽|" +
                "ning 凝宁柠|niu 扭牛钮|nong 浓脓|nu 弩怒|nuan 暖|nv 女|ou 欧鸥|pa 帕怕爬琶|" +
                "pai 拍排派牌|pan 攀潘盘|pang 螃|pao 抛泡炮疱袍跑|pei 培配|pen 喷盆|peng 朋烹碰篷蓬|" +
                "pi 䴙匹屁披琵皮霹|pian 偏片|piao 漂瓢飘|pin 品频|ping 坪屏平瓶苹|po 珀破|pu 仆扑瀑葡蒲谱蹼|" +
                "qi 七企其器奇崎旗栖气汽淇漆砌起骑鳍|qian 前千潜虔钱钳铅|qiang 墙强枪腔|qiao 巧桥橇跷鞘|qie 切|qin 亲侵琴|" +
                "qing 庆情晴清蜻请青|qiu 丘球|qu 去岖曲蛆趣躯驱|quan 全圈拳权泉犬|que 雀|qun 群裙|ran 染然燃|" +
                "rao 扰|re 热|ren 人任刃忍饪|ri 日|rong 容溶熔绒荣蝾|rou 肉|ru 乳儒入如蠕|ruan 软|" +
                "rui 瑞锐|ruo 弱|sa 撒萨|sai 鳃|san 三伞|sang 丧|sao 扫|se 涩色|sen 森|" +
                "seng 僧|sha 杀沙纱莎鲨|shan 山珊衫闪|shang 上伤商尚|shao 哨少烧|she 奢射摄舌蛇麝|" +
                "shen 什深渗神绅身|sheng 升圣声生绳胜|shi 世事使侍匙十史嗜噬士失始实室尸师式拾施时是湿狮矢石示蚀视适食饰|shou 兽受守寿手收狩首|" +
                "shu 书属数术束树梳熟竖舒薯鼠|shua 刷耍|shuang 双霜|shui 水睡税|shun 吮顺|shuo 烁|" +
                "si 丝司四斯死私饲|song 松送|su 素苏速|suan 酸|sui 岁燧碎随|sun 损笋|suo 梭索锁|ta 他塔踏遢|" +
                "tai 台太态泰苔钛|tan 坛坦探檀毯滩贪|tang 堂汤糖镋|tao 套桃淘萄讨逃陶|te 特|teng 腾藤|" +
                "ti 䴘体剃惕提梯涕薙蹄题|tian 天甜|tiao 条调跳鲦|tie 铁|ting 停蜓|tong 同桶筒统通铜|tou 头投透|" +
                "tu 兔图土屠徒涂秃突|tuan 团|tui 推腿|tun 吞豚|tuo 托|wa 娃挖瓦蛙袜|wai 外歪|" +
                "wan 万弯晚玩碗腕蔓|wang 亡望王网|wei 伟位卫危味围尾微未维苇萎|wen 文温瘟纹蚊|wo 我握沃涡窝蜗|" +
                "wu 乌五勿午巫无武污物蜈钨雾鹉|xi 习吸喜夕息昔析洗溪稀系细膝蜥西锡|xia 下侠匣夏虾|xian 仙先显氙现纤线藓衔限险陷霰鲜|" +
                "xiang 乡像向橡相祥箱翔象项香|xiao 啸小效晓枭笑|xie 屑携械蝎蟹谐邂邪鞋|xin 信心新|xing 型幸形性星杏猩腥行醒|" +
                "xiong 兄凶熊胸雄|xiu 修袖锈|xu 虚许须|xuan 悬旋漩炫玄眩选|xue 学穴血雪靴鳕|xun 勋寻薰训逊驯|" +
                "ya 亚压氩牙芽蚜鸦鸭|yan 厌宴岩炎烟焉焰眼胭艳言验魇鼹|yang 养杨样洋羊阳|yao 妖摇曜窑耀腰药要钥|ye 业也叶夜椰液野|" +
                "yi 一以仪伊异忆意抑易椅疑疫翼艺蚁蜴衣谊|yin 引银阴隐音|ying 应影映樱硬英荧莹萤蝇鹦鹰|yong 勇永泳涌用|" +
                "you 优友幼幽悠有柚油游诱鼬|yu 与余域宇浴渔狱玉羽语郁雨预鱼|yuan 元冤原员园圆螈远|yue 月越|yun 云晕运陨|za 杂|" +
                "zai 仔再在栽载|zang 脏葬藏|zao 凿早藻造|ze 泽|zei 贼|zeng 增憎赠|zha 栅渣炸蚱|" +
                "zhan 占展战站绽颤|zhang 掌杖章障|zhao 兆召沼照爪罩|zhe 折着者遮|zhen 侦振珍真砧针镇阵|zheng 争整正筝蒸证|" +
                "zhi 之制帜指掷智枝植止汁治直纸织置脂致蜘质趾|zhong 中忠种终重钟|zhou 咒宙帚昼洲皱轴|zhu 主侏助柱株注烛猪珠祝竹筑著蛛逐|" +
                "zhua 抓|zhuan 砖馔|zhuang 妆撞桩状装|zhui 坠椎赘锥|zhun 准|zhuo 桌镯|zi 兹子字渍紫自|" +
                "zong 棕纵鬃|zou 走|zu 族组诅足|zuan 钻|zui 嘴最|zun 鳟|zuo 作坐左座";
            string[] groups = data.Split('|');
            var readings = new Dictionary<char, string>(1645);
            foreach (string group in groups)
            {
                int split = group.IndexOf(' ');
                string syllable = group.Substring(0, split);
                for (int i = split + 1; i < group.Length; i++) readings.Add(group[i], syllable);
            }
            return readings;
        }
    }
}
