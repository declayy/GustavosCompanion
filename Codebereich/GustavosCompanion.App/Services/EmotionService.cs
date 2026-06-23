using GustavosCompanion.App.Models;
using System.Text.RegularExpressions;

namespace GustavosCompanion.App.Services;

public static class EmotionService
{
    private static readonly string[] _happyKeywords =
        ["haha", "lol", "super", "toll", "klasse", "prima", "wunderbar", "freue", "freude", "glück",
         "great", "awesome", "fantastic", "happy", "love", "wonderful", ":)", "😊", "😄", "🎉",
         "perfekt", "genial", "juhu", "yeah", "yay", "cool", "nice", "herrlich", "wunderschön",
         "macht spaß", "witzig", "lustig", "schön", "gerne", "freut mich", "absolut",
         "brilliant", "wicked", "delightful", "fun", "enjoy", "liebe das", "das gefällt mir",
         "ich liebe", "so gut", "so schön", "macht mich froh", "bin froh", "zufrieden",
         "😍", "🥰", "💖", "✨", "🌟", "👍", "🎊", "😁", "🤩"];

    private static readonly string[] _excitedKeywords =
        ["aufgeregt", "begeistert", "wow", "unglaublich", "krass", "mega", "hammer",
         "excited", "thrilled", "amazing", "incredible", "insane", "wild", "🔥", "⚡", "!!!",
         "kann es kaum erwarten", "brenne darauf", "endlich", "so aufgeregt", "ich fieber",
         "das ist der wahnsinn", "unfassbar", "outrageously", "mind-blowing", "electric",
         "pumped", "hyped", "jetzt geht's los", "los geht's", "YES", "omg", "OMG",
         "🚀", "💥", "🎯", "⚡", "🌪️", "🤯"];

    private static readonly string[] _sadKeywords =
        ["leider", "traurig", "schade", "sorry", "entschuldigung", "bedauerlich", "schmerz",
         "unfortunately", "sad", "apolog", "regret", "miss", "verloren", "😔", "😢", "💔",
         "vermisse", "heimweh", "einsam", "allein", "fehlt mir", "weh", "verletzt",
         "enttäuscht", "enttäuschend", "tut mir leid", "bitter", "schwer",
         "lonely", "hurt", "disappointed", "heartbroken", "ache", "grieve",
         "😞", "😥", "🥺", "💧", "😿", "🫂"];

    private static readonly string[] _angryKeywords =
        ["wütend", "ärgerlich", "nervt", "idiot", "dumm", "scheiß", "hasse", "genervt", "frustriert",
         "angry", "furious", "annoyed", "irritated", "hate", "stupid", "damn", "hell", "😤", "😠", "🤬",
         "unverschämt", "frechheit", "nervig", "mist", "muss doch nicht sein", "so ein",
         "verdammt", "blöd", "unfair", "empört", "nicht okay", "outrageous", "ridiculous",
         "absurd", "pissed", "rage", "fumes", "grrr", "ugh", "seriously?!",
         "😡", "🙄", "💢", "🤦", "🖕"];

    private static readonly string[] _thinkingKeywords =
        ["hmm", "lass mich", "ich überlege", "moment", "interessant", "mal sehen", "vielleicht",
         "let me think", "interesting", "consider", "perhaps", "maybe", "...", "🤔",
         "überlege", "nachdenk", "analysier", "grübel", "mal kurz", "einen moment",
         "gute frage", "schwierige frage", "kompliziert", "schwer zu sagen",
         "hm", "na ja", "irgendwie", "eigentlich", "ich frage mich",
         "curious", "ponder", "reflect", "examine", "assess", "evaluate",
         "🧐", "💭", "🤨"];

    private static readonly string[] _surprisedKeywords =
        ["wirklich?", "ernsthaft?", "erstaunlich", "warte mal", "nicht erwartet",
         "really?", "seriously?", "wait", "no way", "whoa", "!!", "😲", "😮", "🫢",
         "ach was", "das wusste ich nicht", "oh!", "oh mein gott", "das ist neu",
         "überraschend", "unerwartet", "wer hätte das gedacht", "so ein zufall",
         "ungeahnt", "das ist ja", "schock", "staunen",
         "oh wow", "nein!", "doch!", "unmöglich", "nicht wahr",
         "jaw-dropping", "astonishing", "shocking", "startling",
         "😯", "🫣", "😱", "🙀", "‼️"];

    // Action patterns → emotion mapping (from *action* text in responses)
    private static readonly (string[] Patterns, EmotionState Emotion)[] _actionEmotions =
    [
        (["lacht", "lachen", "laughs", "laughing", "giggles", "kichert"], EmotionState.Happy),
        (["lächelt", "grinst", "smiles", "grins", "freut"], EmotionState.Happy),
        (["springt", "aufgeregt", "jubelt", "excited", "jumps"], EmotionState.Excited),
        (["überrascht", "erschrocken", "surprised", "shocked", "gasp"], EmotionState.Surprised),
        (["seufzt", "traurig", "weint", "sighs", "sad", "cries"], EmotionState.Sad),
        (["wütend", "angry", "glares", "starrt", "verschränkt die arme"], EmotionState.Angry),
        (["denkt", "überlegt", "thinks", "ponders", "tippt sich"], EmotionState.Thinking),
    ];

    private static readonly Regex _actionPattern = new(@"\*([^*]+)\*", RegexOptions.Compiled);

    /// <summary>Detect emotion from bot response — uses the LAST matched action marker (final state).</summary>
    public static EmotionState Detect(string text)
    {
        // Phase 1: parse *action* markers — keep scanning to find the LAST emotion match
        EmotionState? lastActionEmotion = null;
        foreach (Match m in _actionPattern.Matches(text))
        {
            var action = m.Groups[1].Value;
            foreach (var (patterns, emotion) in _actionEmotions)
                foreach (var p in patterns)
                    if (action.Contains(p, StringComparison.OrdinalIgnoreCase))
                        lastActionEmotion = emotion;
        }
        if (lastActionEmotion.HasValue) return lastActionEmotion.Value;

        // Phase 2: keyword scan of full response
        if (ContainsAny(text, _angryKeywords))     return EmotionState.Angry;
        if (ContainsAny(text, _excitedKeywords))   return EmotionState.Excited;
        if (ContainsAny(text, _surprisedKeywords)) return EmotionState.Surprised;
        if (ContainsAny(text, _happyKeywords))     return EmotionState.Happy;
        if (ContainsAny(text, _sadKeywords))       return EmotionState.Sad;
        if (ContainsAny(text, _thinkingKeywords))  return EmotionState.Thinking;
        return EmotionState.Idle;
    }

    /// <summary>
    /// Extract gesture names from *action* markers in the response.
    /// Returns deduplicated set matching PoseLibrary.Poses keys.
    /// </summary>
    public static IEnumerable<string> ExtractGestures(string text)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);

        foreach (Match m in _actionPattern.Matches(text))
        {
            var a = m.Groups[1].Value;

            // ── Arm / hand gestures ───────────────────────────────────────
            if (Contains(a, "winkt", "waves", "waving", "winken"))
                result.Add("wave");
            if (Contains(a, "zeigt auf", "zeigt hin", "zeigt mit dem finger", "points", "pointing", "streckt den finger"))
                result.Add("point");
            if (Contains(a, "zuckt mit den schultern", "schulterzucken", "shrugs", "achselzucken", "zuckt die schultern"))
                result.Add("shrug");
            if (Contains(a, "verschränkt die arme", "arms crossed", "arme verschränkt", "arme gekreuzt", "kreuzt die arme"))
                result.Add("arms_crossed");
            if (Contains(a, "klatscht", "klatscht beifall", "claps", "applaudiert", "applauds"))
                result.Add("clap");
            if (Contains(a, "daumen hoch", "thumbs up", "zeigt daumen", "gut gemacht-zeichen"))
                result.Add("thumbs_up");
            if (Contains(a, "stemmt die hände", "hände in die hüften", "hands on hips", "hüften"))
                result.Add("hands_on_hips");
            if (Contains(a, "facepalm", "schlägt sich vor die stirn", "hand vors gesicht", "bedeckt gesicht"))
                result.Add("facepalm");
            if (Contains(a, "jubelt", "victory", "sieg", "siegespose", "hände in die luft"))
                result.Add("victory");

            // ── Head gestures ─────────────────────────────────────────────
            if (Contains(a, "nickt", "nods", "nodding", "nicken"))
                result.Add("nod");
            if (Contains(a, "schüttelt den kopf", "kopf schüttelt", "shakes head", "kopfschütteln"))
                result.Add("shake");
            if (Contains(a, "neigt den kopf", "tilts head", "kopf zur seite", "kopf schief"))
                result.Add("tilt_head");
            if (Contains(a, "schaut weg", "blickt weg", "looks away", "dreht den kopf weg"))
                result.Add("look_away");

            // ── Full-body ─────────────────────────────────────────────────
            if (Contains(a, "verbeugt", "bows", "bowing", "verbeugung"))
                result.Add("bow");
            if (Contains(a, "streckt sich", "reckt sich", "stretches", "dehnt sich"))
                result.Add("stretch");
            if (Contains(a, "tippt sich ans kinn", "denkt nach", "überlegt tief", "thinks", "ponders", "denkt intensiv"))
                result.Add("think");
            if (Contains(a, "lehnt sich vor", "lehnt sich nach vorne", "leans forward", "beugt sich vor"))
                result.Add("lean_forward");
            if (Contains(a, "schüchtern", "verlegen", "errötet", "shy", "embarrassed", "versteckt das gesicht"))
                result.Add("shy");
            if (Contains(a, "aufgeregt hüpft", "hüpft vor freude", "excited", "springt auf der stelle", "nicht still sitzen"))
                result.Add("excited");
            if (Contains(a, "tanzt", "dancing", "wippt", "groovt", "dance", "schwingt die hüften"))
                result.Add("dance");
            if (Contains(a, "wütend", "ballt die fäuste", "angry stance", "drohend", "stern gaze"))
                result.Add("angry");
            if (Contains(a, "schläft", "schläft ein", "yawns", "gähnt", "schlummert", "nickt ein"))
                result.Add("sleep");

            // ── Expressive additions ──────────────────────────────────────────
            if (Contains(a, "salutiert", "salute", "grüßt militärisch", "salut"))
                result.Add("salute");
            if (Contains(a, "jazz hands", "flattert mit den händen", "finger spreizen"))
                result.Add("jazz_hands");
            if (Contains(a, "lehnt cool", "cool zurück", "lässig", "leans back coolly", "relaxt zurück"))
                result.Add("cool");
            if (Contains(a, "lugt hervor", "späht", "peeks", "linst", "schaut vorsichtig"))
                result.Add("peek");
            if (Contains(a, "streckt sich nach hinten", "rücken strecken", "stretches back", "dehnt den rücken"))
                result.Add("stretch_back");
            if (Contains(a, "senkt den kopf", "schaut nach unten", "looks down", "kopf runter"))
                result.Add("head_down");
            if (Contains(a, "blinzelt", "zwinkert", "winks", "augenzwinkern", "blinkt"))
                result.Add("wink");
            if (Contains(a, "kusshand", "kusshändchen", "air kiss", "wirft einen kuss", "puschtet kuss"))
                result.Add("air_kiss");
            if (Contains(a, "fingerpistolen", "finger guns", "zeigt mit beiden fingern", "pistolen-geste"))
                result.Add("finger_guns");
            if (Contains(a, "herzhände", "heart hands", "herzzeichen", "♥-hände", "heart sign"))
                result.Add("heart_hands");
            if (Contains(a, "idol-pose", "idol pose", "posiert", "modelt", "idol"))
                result.Add("idol_pose");
            if (Contains(a, "laufsteg", "runway", "stolziert auf dem laufsteg", "catwalk"))
                result.Add("runway");
            if (Contains(a, "dreht sich", "dreht um", "spins", "spinning", "dreht eine runde"))
                result.Add("spin");
            if (Contains(a, "springt hoch", "macht einen sprung", "jumps up", "hüpft"))
                result.Add("jump");

            // ── Sensual / Body ────────────────────────────────────────────────
            if (Contains(a, "wölbt den rücken", "macht einen bogen", "arches back", "rücken wölben", "wölbt sich"))
                result.Add("back_arch");
            if (Contains(a, "schwenkt die hüften", "hüftschwung", "hip sway", "hüften schwingen", "hüften kreisen"))
                result.Add("hip_sway");
            if (Contains(a, "lehnt sich verführerisch", "verführerisch anlehnen", "seductive lean", "lümmelt verführerisch"))
                result.Add("seductive_lean");
            if (Contains(a, "räkelt sich", "streckt sich genüsslich", "lounges", "liegt lässig", "lehnt entspannt"))
                result.Add("lounging");
            if (Contains(a, "streckt die arme hoch", "reckt sich in die höhe", "reaches up", "arme hochstrecken"))
                result.Add("reach_up");
            if (Contains(a, "schaut über die schulter", "blickt zurück", "looks over shoulder", "über-schulter-blick"))
                result.Add("over_shoulder");
            if (Contains(a, "kippt die hüfte", "hüfte kippen", "hip tilt", "hüften neigen"))
                result.Add("hip_tilt");
            if (Contains(a, "körperwelle", "macht eine welle", "body wave", "wellenbewegung"))
                result.Add("body_wave");
            if (Contains(a, "brust raus", "streckt die brust", "chest forward", "busem vor", "brust vor"))
                result.Add("chest_forward");
            if (Contains(a, "katzenstreckung", "streckt sich wie eine katze", "cat stretch", "macht eine katze"))
                result.Add("cat_stretch");
            if (Contains(a, "stolziert", "stolz geht", "struts", "stolz schreitet", "geht stolz"))
                result.Add("strut");
            if (Contains(a, "dreht sich sinnlich", "sinnliche drehung", "sensual tilt", "sinnlich neigt"))
                result.Add("sensual_tilt");
            if (Contains(a, "verführerischer blick", "wirft einen verführerischen blick", "alluring look", "verführerisch anschaut"))
                result.Add("alluring_look");
            if (Contains(a, "windet sich", "schlängelt sich", "writhes", "windungen macht", "sich winden"))
                result.Add("writhe");
            if (Contains(a, "umarmt sich selbst", "arms around herself", "embrace self", "verschränkt die arme um sich"))
                result.Add("embrace_self");
            if (Contains(a, "schaukelt sanft", "wiegt sich", "sways", "schwingt sanft", "schwingen"))
                result.Add("sway");

            // ── New expressive poses ──────────────────────────────────────────
            if (Contains(a, "schreibt in die luft", "air writing", "schreibgeste", "zeichnet in die luft"))
                result.Add("write_in_air");
            if (Contains(a, "kratzt sich am kopf", "reibt sich den kopf", "head scratch", "ratlos kratzen"))
                result.Add("head_scratch");
            if (Contains(a, "macht einen handstand", "handstand", "auf den händen"))
                result.Add("handstand");
            if (Contains(a, "rennt weg", "läuft kurz weg", "flüchtet", "run away", "dash away"))
                result.Add("run_away");
            if (Contains(a, "purzelbaum", "überschlag", "cartwheel", "rolle nach vorne", "rolle zur seite"))
                result.Add("cartwheel");
            if (Contains(a, "posiert dramatisch", "dramatisch posiert", "dramatic pose", "dramatische geste"))
                result.Add("dramatic_pose");
            if (Contains(a, "zeigt muskeln", "muskeln zeigen", "bicep flex", "flexen", "flex muscles"))
                result.Add("flex");
            if (Contains(a, "arrogant", "blickt arrogant", "arroganter blick", "hochnäsig", "überheblich"))
                result.Add("arrogant");
            if (Contains(a, "leckt die lippen", "lip lick", "züngelt", "lick lips", "streicht über die lippen"))
                result.Add("lip_lick");
            if (Contains(a, "streicht durch das haar", "fährt durch das haar", "hair stroke", "hair toss", "haare zurückwerfen"))
                result.Add("hair_stroke");
            if (Contains(a, "beißt auf die lippe", "lip bite", "beißt sich auf die lippe", "unterlippebiss"))
                result.Add("lip_bite");
            if (Contains(a, "spielt mit dem hoodie", "zieht am saum", "spielt mit dem stoff", "zieht am kragen"))
                result.Add("play_clothing");

            // ── Explicit / intimate poses ─────────────────────────────────────
            if (Contains(a, "zieht sich aus", "zieht sich langsam aus", "undresses", "entkleidet", "zieht sich nackt"))
                result.Add("undress");
            if (Contains(a, "knöpft auf", "knöpft ab", "unbuttons", "öffnet die knöpfe", "knopf auf"))
                result.Add("unbutton");
            if (Contains(a, "lässt das kleid fallen", "kleid fällt", "drop clothing", "wirft kleidung ab", "kleidung fällt"))
                result.Add("drop_clothing");
            if (Contains(a, "streift den hoodie ab", "zieht hoodie aus", "removes hoodie", "hoodie runter", "zieht den hoodie"))
                result.Add("remove_hoodie");
            if (Contains(a, "räkelt sich nackt", "liegt nackt", "naked lounge", "nackt lümmeln", "nackt strecken"))
                result.Add("naked_lounge");
            if (Contains(a, "legt sich sinnlich hin", "legt sich hin", "lies down", "legt sich auf", "legt sich nieder"))
                result.Add("lie_down");
            if (Contains(a, "spreizt die beine", "beine spreizen", "spreads legs", "öffnet die beine"))
                result.Add("spread_legs");
            if (Contains(a, "lädt ein", "lädt verführerisch ein", "beckons", "winkt heran", "fordert auf", "beckoning"))
                result.Add("beckoning");
            if (Contains(a, "berührt sich selbst", "fasst sich an", "touches herself", "selbst berühren", "greift an sich"))
                result.Add("self_touch");
            if (Contains(a, "posiert aufreizend", "aufreizende pose", "provocative pose", "laszive pose", "lasziv posiert"))
                result.Add("provocative_pose");
            if (Contains(a, "biegt sich vor", "beugt sich nach vorne", "bends forward", "lehnt sich weit vor", "vorbeugen"))
                result.Add("bend_forward");
            if (Contains(a, "zeigt den rücken", "rücken zeigen", "shows back", "dreht den rücken zu", "kehrt den rücken"))
                result.Add("show_back");
            if (Contains(a, "dreht sich langsam", "dreht sich langsam um", "slow turn", "dreht sich langsam herum"))
                result.Add("slow_turn");
            if (Contains(a, "erotische pose", "macht eine erotische", "erotic pose", "sinnliche pose", "verführerische pose"))
                result.Add("erotic_pose");
            if (Contains(a, "schmiegt sich an", "kuschelt sich", "snuggles", "kuschelt heran", "drückt sich an"))
                result.Add("snuggle_lean");
        }

        return result;
    }

    private static bool Contains(string text, params string[] terms)
    {
        foreach (var t in terms)
            if (text.Contains(t, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool ContainsAny(string text, string[] keywords)
    {
        foreach (var kw in keywords)
            if (text.Contains(kw, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
