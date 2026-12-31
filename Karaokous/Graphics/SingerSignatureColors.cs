using System.Collections.Frozen;
using System.Drawing;
using System.Text;

namespace Karaokous;

/// <summary>Recognize named vocal parts without guessing from a song's artist or title.</summary>
internal static class SingerSignatureColors
{
    static readonly FrozenDictionary<string, Color> Colors = Build();

    // Chart authors often include a voicebank version, language, or an ASS
    // position alongside the name. Never search for a short alias inside a name.
    static readonly FrozenSet<string> Qualifiers = new[]
    {
        "V2", "V3", "V4", "V4X", "V5", "V6", "V6AI", "NT", "AI", "SV", "SynthV", "UTAU",
        "VOCALOID", "VOICEVOX", "NEUTRINO", "CeVIO",
        "Append", "Act2", "Power", "Soft", "Dark", "Light", "Sweet", "Solid", "Vivid", "Warm",
        "Cold", "Serious", "Native", "Whisper", "English", "Japanese", "Chinese", "ENG", "JPN",
        "CHN", "Up", "Down", "Main", "Lead", "Harmony"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    static bool IsQualifier(string word) => Qualifiers.Contains(word) ||
        word[0] is 'P' or 'p' && int.TryParse(word.AsSpan(1), out _);

    public static Color? Find(string name)
    {
        // Normalize full-width Latin text and half-width kana. Accept bilingual
        // labels when both names identify the same singer, never a duet label.
        string normalized = name.Normalize(NormalizationForm.FormKC);
        Color? match = null;
        foreach (string label in normalized.Split(['(', ')', '[', ']', '【', '】', '/', '|'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] words = label.Split([' ', '\t', '-', '_', '.', '・', ':'], StringSplitOptions.RemoveEmptyEntries);
            if (!Colors.TryGetValue(string.Concat(words), out var color))
            {
                string key = string.Concat(words.Where(word => !IsQualifier(word)));
                if (key.Length == 0)
                    continue;
                if (!Colors.TryGetValue(key, out color))
                    return null;
            }

            if (match.HasValue && match.Value != color)
                return null;
            match = color;
        }
        return match;
    }

    // These are display colors chosen for legibility on stage. Keep similar
    // characters recognizable while giving them visibly different shades.
    static FrozenDictionary<string, Color> Build()
    {
        var colors = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);

        void Add(int rgb, params string[] names)
        {
            var color = Color.FromArgb(unchecked((int)0xFF000000) | rgb);
            foreach (string name in names)
                colors.Add(name.Replace(" ", ""), color);
        }

        // Piapro
        Add(0x39D6D1, "Hatsune Miku", "Miku Hatsune", "Miku", "初音ミク", "初音未来", "初音未來", "ミク", "はつねみく", "하츠네 미쿠");
        Add(0xFFCA32, "Kagamine Rin", "Rin Kagamine", "Rin", "鏡音リン", "镜音铃", "鏡音鈴", "リン", "かがみねりん", "카가미네 린");
        Add(0xFFF261, "Kagamine Len", "Len Kagamine", "Len", "鏡音レン", "镜音连", "鏡音連", "镜音莲", "レン", "かがみねれん", "카가미네 렌");
        Add(0xFF92C2, "Megurine Luka", "Luka Megurine", "Luka", "巡音ルカ", "巡音流歌", "ルカ", "めぐりねるか", "메구리네 루카");
        Add(0x528DFF, "KAITO", "カイト", "かいと", "카이토");
        Add(0xF35A45, "MEIKO", "メイコ", "めいこ", "메이코");

        // Internet Co. and other Japanese VOCALOID voices
        Add(0x84DD55, "GUMI", "Megpoid", "Megpoid GUMI", "メグッポイド", "グミ", "구미");
        Add(0xA67AFF, "Kamui Gakupo", "Gakupo Kamui", "Gakupo", "Gackpoid", "Gakupoid", "Gackpo", "神威がくぽ", "がくぽ", "がくっぽいど");
        Add(0xFFDF4A, "Lily", "リリィ");
        Add(0x69D899, "Ryuto", "Ryuuto", "Gachapoid", "リュウト", "ガチャッポイド");
        Add(0xFF5886, "CUL", "カル");
        Add(0xFF957A, "kokone", "心響", "ここね");
        Add(0xDB8DF2, "Chika", "チカ");
        Add(0x6288FF, "Otomachi Una", "Una Otomachi", "Una", "音街ウナ", "ウナ");
        Add(0xFF80B3, "VY1", "Mizki", "ミズキ");
        Add(0xFF629B, "VY2", "Yuma", "勇馬");
        Add(0xCCD8FF, "Utatane Piko", "Piko Utatane", "Piko", "歌手音ピコ", "ピコ");
        Add(0xE2B1FF, "IA", "イア");
        Add(0xBF91F9, "v flower", "flower", "フラワ", "フラワー");
        Add(0xF35158, "Fukase", "深瀬");
        Add(0xFFDA87, "MAYU", "マユ");
        Add(0x56DFFF, "Aoki Lapis", "Lapis Aoki", "蒼姫ラピス", "ラピス");
        Add(0x8489ED, "Merli", "メルリ");
        Add(0xFF75B8, "Tone Rion", "Rion Tone", "兎眠りおん", "りおん");
        Add(0x80F2CB, "Yumemi Nemu", "Nemu Yumemi", "夢眠ネム");
        Add(0xFFA452, "Galaco", "ギャラ子");
        Add(0xFC84AC, "Rana", "ラナ");
        Add(0xFF68A7, "MEIKA Hime", "Hime Meika", "鳴花ヒメ", "ヒメ");
        Add(0x74B8FF, "MEIKA Mikoto", "Mikoto Meika", "鳴花ミコト", "ミコト");

        // AHS, Tohoku and related singing voices
        Add(0xF55659, "Kaai Yuki", "Yuki Kaai", "歌愛ユキ", "ユキ");
        Add(0x6EABDD, "Hiyama Kiyoteru", "Kiyoteru Hiyama", "Kiyoteru", "氷山キヨテル", "キヨテル");
        Add(0xFF7268, "SF A2 miki", "SF A2 開発コード miki", "miki", "開発コードmiki");
        Add(0xFF5459, "Nekomura Iroha", "Iroha Nekomura", "猫村いろは");
        Add(0xC594FA, "Yuzuki Yukari", "Yukari Yuzuki", "Yukari", "結月ゆかり", "ゆかり");
        Add(0xFFA744, "Kizuna Akari", "Akari Kizuna", "Akari", "紲星あかり", "あかり");
        Add(0x70D999, "Tohoku Zunko", "Touhoku Zunko", "Zunko Tohoku", "Zunko", "東北ずん子", "ずん子");
        Add(0xFF6685, "Tohoku Kiritan", "Touhoku Kiritan", "Kiritan Tohoku", "Kiritan", "東北きりたん", "きりたん");
        Add(0xE3B6FF, "Tohoku Itako", "Touhoku Itako", "Itako Tohoku", "Itako", "東北イタコ", "イタコ");
        Add(0xAAE34C, "Zundamon", "Stumdamon", "ずんだもん", "ズンダモン", "즌다몬");
        Add(0xFF87CE, "Shikoku Metan", "Metan Shikoku", "Metan", "四国めたん", "めたん");
        Add(0xFC9CAC, "Haruno Sora", "Sora Haruno", "桜乃そら");
        Add(0xFFD351, "Tsurumaki Maki", "Maki Tsurumaki", "弦巻マキ");
        Add(0xFF778F, "Kotonoha Akane", "Akane Kotonoha", "琴葉茜");
        Add(0x78BAFF, "Kotonoha Aoi", "Aoi Kotonoha", "琴葉葵");
        Add(0x7FE7CA, "Kyomachi Seika", "Seika Kyomachi", "京町セイカ");
        Add(0xFFA56C, "Koharu Rikka", "Rikka Koharu", "小春六花");
        Add(0xF88ABD, "Natsuki Karin", "Karin Natsuki", "夏色花梨");
        Add(0x80BCF5, "Hanakuma Chifuyu", "Chifuyu Hanakuma", "花隈千冬");

        // UTAU, derivatives and independent voices
        Add(0xFF394C, "Kasane Teto", "Teto Kasane", "Teto", "重音テト", "重音テトSV", "テト", "かさねてと", "카사네 테토");
        Add(0xFFDC2B, "Akita Neru", "Neru Akita", "Neru", "亞北ネル", "亜北ネル", "ネル");
        Add(0xCBBAD9, "Yowane Haku", "Haku Yowane", "Haku", "弱音ハク", "ハク");
        Add(0xAD92E9, "Utane Uta", "Uta Utane", "Defoko", "唄音ウタ", "デフォ子");
        Add(0xFFA8CA, "Momone Momo", "Momo Momone", "桃音モモ");
        Add(0xFF695E, "Namine Ritsu", "Ritsu Namine", "Ritsu", "波音リツ");
        Add(0x4CBCE9, "Yokune Ruko", "Ruko Yokune", "Ruko", "欲音ルコ");
        Add(0xFF6077, "Sukone Tei", "Tei Sukone", "健音テイ");
        Add(0xFFA34B, "Adachi Rei", "Rei Adachi", "足立レイ");
        Add(0x78B7FE, "Matsudappoiyo", "松田っぽいよ");
        Add(0xAE8AEA, "Gekiyaku", "ゲキヤク");
        Add(0xABCCD8, "Kazehiki", "カゼヒキ");

        // CeVIO and other synthesis libraries
        Add(0xFFB36C, "OИE", "ONE ARIA", "オネ");
        Add(0xFEB9C5, "Sato Sasara", "Satou Sasara", "Sasara Sato", "さとうささら");
        Add(0x8ABAF5, "Suzuki Tsuzumi", "Tsuzumi Suzuki", "すずきつづみ");
        Add(0xFFA5CF, "KAFU", "可不", "かふ");
        Add(0x70BCF2, "SEKAI", "星界");
        Add(0xC2A0FF, "RIME", "裏命");
        Add(0xFF866A, "COKO", "狐子");
        Add(0x6FD9C6, "HARU", "羽累");
        Add(0xA4C1EC, "Eleanor Forte", "エレノアフォルテ");
        Add(0xFFB95C, "SOLARIA");
        Add(0xAD97F5, "ASTERIAN");

        // Chinese, Korean and English voicebanks
        Add(0x65C9FB, "Luo Tianyi", "Lou Tianyi", "Tianyi Luo", "Tianyi", "洛天依");
        Add(0xF75A53, "Yuezheng Ling", "Ling Yuezheng", "乐正绫", "樂正綾");
        Add(0x75C8A1, "Yuezheng Longya", "Longya Yuezheng", "乐正龙牙", "樂正龍牙");
        Add(0x77E0CD, "Yanhe", "言和");
        Add(0x8EACFF, "Zhiyu Moke", "Moke Zhiyu", "徵羽摩柯");
        Add(0xB696EA, "Mo Qingxian", "Qingxian Mo", "墨清弦");
        Add(0x9181EF, "Xingchen", "Stardust", "星尘", "星塵");
        Add(0xF597D2, "Xin Hua", "心华", "心華");
        Add(0xFFD36A, "SeeU", "시유");
        Add(0xFF9CCD, "UNI", "유니");
        Add(0x89E668, "SONiKA");
        Add(0xF8D679, "OLIVER");
        Add(0x72D2C7, "AVANNA");
        Add(0x95BEFA, "YOHIOloid");
        Add(0xF8935A, "DEX");
        Add(0xFF986F, "DAINA");
        Add(0xFF4875, "RUBY");
        return colors.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }
}
