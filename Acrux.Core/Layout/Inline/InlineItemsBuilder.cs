using Acrux.Core.Dom;
using System.Text;

namespace Acrux.Core.Layout.Inline;

/// <summary>
/// Collects InlineItems from a DOM subtree and produces the text content
/// string that item offsets index into. Mirrors inline_items_builder.cc
/// (whitespace collapsing, break opportunities, control items).
/// </summary>
public class InlineItemsBuilder
{
    private readonly Element _block;
    private readonly ComputedStyle _style;
    private readonly InlineItemsData _data;
    private readonly StringBuilder _text = new();
    private int _itemCountLimit = int.MaxValue;
    private int _bidiLevel;
    private bool _pendingCollapsibleSpace;
    private bool _hasContent;
    private bool _isAtEndOfParagraph;
    private int _startIndexText = -1; // start of the currently accumulated text run
    // Style of the text run currently being accumulated, and of a pending
    // collapsible space. Without these, FlushTextRun falls back to the block's
    // own style and every inline run (e.g. a <span> with its own font-size)
    // would be shaped at the wrong size.
    private ComputedStyle? _pendingRunStyle;
    private ComputedStyle? _pendingSpaceStyle;

    public InlineItemsBuilder(Element block, ComputedStyle style, InlineItemsData data)
    {
        _block = block;
        _style = style;
        _data = data;
    }

    public InlineItemsBuilder(InlineNode node, InlineItemsData data)
    {
        _block = node.DOMNode;
        _style = node.Style;
        _data = data;
    }

    public int Size() => _data.Items.Count;

    public void CollectInlines(int maxItems)
    {
        _itemCountLimit = maxItems;
        _text.Clear();
        _data.Items.Clear();
        bool atStartOfParagraph = true;
        CollectChildren(_block, _style, atStartOfParagraph);
        ExitBlock();
        _data.TextContent = _text.ToString();
        _data.HasText = _data.Items.Any(i => i.IsText || i.Type == InlineItem.InlineItemType.Control);
    }

    private void CollectChildren(Element parent, ComputedStyle inheritedStyle, bool atStartOfParagraph)
    {
        bool first = atStartOfParagraph;
        foreach (var child in parent.Children)
        {
            if (child is TextNode tn)
            {
                var style = parent.ComputedStyle ?? inheritedStyle;
                AppendText(tn.Data ?? "", style, parent,
                    new LayoutText(tn, tn.Data ?? ""), first);
            }
            else if (child is Element el)
            {
                first = CollectElement(el, inheritedStyle, first);
            }
        }
        _isAtEndOfParagraph = true;
    }

    /// <summary>Dispatch a child element to the appropriate item factory.</summary>
    private bool CollectElement(Element el, ComputedStyle inheritedStyle, bool atStartOfParagraph)
    {
        var style = el.ComputedStyle ?? inheritedStyle;
        if (style.Display == DisplayType.None)
            return atStartOfParagraph;

        if (el.TagName == "BR")
        {
            AppendControlItem('\n', TextItemType.kForcedLineBreak, el, isGenerated: true);
            return false;
        }
        if (el.TagName == "WBR")
        {
            AppendControlItem('\u200B', TextItemType.kFlowControl, el, isGenerated: true);
            return false;
        }

        if (style.Float != FloatType.None)
        {
            AppendFloating(el, style);
            return atStartOfParagraph;
        }
        if (style.Position is PositionType.Absolute or PositionType.Fixed)
        {
            AppendOutOfFlowPositioned(el, style);
            return atStartOfParagraph;
        }

        if (IsAtomicInlineElement(el, style))
        {
            AppendAtomicInline(el, style);
            return false;
        }

        bool isInline = style.Display is DisplayType.Inline or DisplayType.InlineBlock or DisplayType.Contents;
        if (isInline && el.Children.Count == 0)
        {
            // Empty inline: emit open/close tags so styles are tracked.
            AppendOpenTag(el, style);
            AppendCloseTag(el, style);
            return atStartOfParagraph;
        }
        if (isInline)
        {
            AppendOpenTag(el, style);
            bool first = atStartOfParagraph;
            foreach (var child in el.Children)
            {
                if (child is TextNode inner)
                    AppendText(inner.Data ?? "", el.ComputedStyle ?? style, el, new LayoutText(inner, inner.Data ?? ""), first);
                else if (child is Element childEl)
                    first = CollectElement(childEl, el.ComputedStyle ?? style, first);
            }
            // The element's text must precede its CloseTag item; a still-pending
            // run (element ending without trailing whitespace) would otherwise be
            // flushed after the tag and painted outside the popped box state.
            FlushTextRun();
            AppendCloseTag(el, style);
            return !atStartOfParagraph || HasContent();
        }

        // Block-level element in an inline context.
        FlushTextRun();
        AppendBlockInInline(el, style);
        return false;
    }

    public bool HasContent() => _hasContent;

    private static bool IsAtomicInlineElement(Element el, ComputedStyle style)
    {
        if (style.Display is DisplayType.InlineBlock or DisplayType.InlineFlex or DisplayType.InlineGrid or DisplayType.InlineTable
            // A ruby box is an atomic inline on the line (CSS Ruby 1 §3): it takes its own
            // shrink-to-fit box from its inline children (measured: div[display:ruby] is
            // 64x17, the sum of its children), so it must not recurse as a normal inline.
            or DisplayType.Ruby or DisplayType.RubyText)
            return true;
        return el.TagName is "IMG" or "CANVAS" or "INPUT" or "SELECT" or "TEXTAREA" or "IFRAME" or "EMBED" or "OBJECT" or "VIDEO" or "AUDIO";
    }

    // ------------------------------------------------------------------
    // Item factories.
    // ------------------------------------------------------------------

    private void AppendOpenTag(Element element, ComputedStyle style)
    {
        if (_data.Items.Count >= _itemCountLimit) return;
        // Text that came before this element must be styled by the previous box,
        // not by the element being opened: flush any pending run first so the
        // tag lands at the current end position.
        FlushTextRun();
        int offset = CurrentTextOffset();
        _data.Items.Add(new InlineItem(InlineItem.InlineItemType.OpenTag, offset, offset, element) { BidiLevel = _bidiLevel });
    }

    private void AppendCloseTag(Element element, ComputedStyle style)
    {
        if (_data.Items.Count >= _itemCountLimit) return;
        int offset = CurrentTextOffset();
        _data.Items.Add(new InlineItem(InlineItem.InlineItemType.CloseTag, offset, offset, element) { BidiLevel = _bidiLevel });
    }

    /// <summary>
    /// The next text position a tag or placeholder belongs at. If a text run is
    /// still pending, the tag must sit at the START of that run (the position
    /// right after the previously flushed run), not past the run's end — using
    /// _text.Length here would leave a gap the line breaker cannot walk across.
    /// </summary>
    private int CurrentTextOffset() => _startIndexText >= 0 ? _startIndexText : _text.Length;

    private void AppendFloating(Element element, ComputedStyle style)
    {
        FlushTextRun();
        int offset = _text.Length;
        _text.Append('\uFFFC');
        _data.Items.Add(new InlineItem(InlineItem.InlineItemType.Floating, offset, offset + 1, element)
        { BidiLevel = _bidiLevel, IsOpaqueToCollapsing = true });
        _hasContent = true;
    }

    private void AppendOutOfFlowPositioned(Element element, ComputedStyle style)
    {
        FlushTextRun();
        int offset = _text.Length;
        _text.Append('\uFFFC');
        _data.Items.Add(new InlineItem(InlineItem.InlineItemType.OutOfFlowPositioned, offset, offset + 1, element)
        { BidiLevel = _bidiLevel, IsOpaqueToCollapsing = true });
        _hasContent = true;
    }

    private void AppendBlockInInline(Element element, ComputedStyle style)
    {
        FlushTextRun();
        int offset = _text.Length;
        _data.Items.Add(new InlineItem(InlineItem.InlineItemType.BlockInInline, offset, offset, element)
        { BidiLevel = _bidiLevel, IsOpaqueToCollapsing = true });
        _hasContent = true;
    }

    private void AppendAtomicInline(Element element, ComputedStyle style)
    {
        FlushTextRun();
        int offset = _text.Length;
        _text.Append('\uFFFC');
        _data.Items.Add(new InlineItem(InlineItem.InlineItemType.AtomicInline, offset, offset + 1, element)
        { BidiLevel = _bidiLevel, IsOpaqueToCollapsing = true, StyleOverride = style });
        _hasContent = true;
    }

    private void AppendControlItem(char character, TextItemType textType, Element? element, bool isGenerated)
    {
        FlushTextRun();
        int offset = _text.Length;
        _text.Append(character);
        _data.Items.Add(new InlineItem(InlineItem.InlineItemType.Control, offset, offset + 1, element)
        {
            TextType = textType,
            BidiLevel = _bidiLevel,
            IsGeneratedForLineBreak = isGenerated,
            IsOpaqueToCollapsing = true,
        });
        _hasContent = true;
    }

    private void AppendBidiControlItem(char character, Element? element)
    {
        FlushTextRun();
        int offset = _text.Length;
        _text.Append(character);
        if (character == '\u2069' || character == '\u202C')
            _bidiLevel = Math.Max(0, _bidiLevel - 1);
        else
            _bidiLevel++;
        _data.Items.Add(new InlineItem(InlineItem.InlineItemType.BidiControl, offset, offset + 1, element)
        { BidiLevel = _bidiLevel, IsOpaqueToCollapsing = true });
    }

    // ------------------------------------------------------------------
    // Text processing: mirrors AppendText() / ProcessTextItem().
    // ------------------------------------------------------------------

    /// <summary>
    /// Shared text-transform implementation. Idempotent, so the painter may
    /// re-apply it to already-transformed run text without corrupting it.
    /// </summary>
    public static string ApplyTextTransform(string text, string? transform)
    {
        if (string.IsNullOrEmpty(transform) || transform == "none") return text;
        // CSS Text 4 §6.1: 'text-transform' is a <'text-transform'> list, so several
        // keywords may be given and they apply in the order written. Edge implements
        // neither the list nor 'full-width' (a multi-keyword value computes to 'none'
        // there), so this is a deliberate step past the reference engine rather than a
        // divergence from a behaviour it has — see the note in docs/CSS-HANDOFF.md §4.
        string result = text;
        foreach (var token in transform.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            switch (token)
            {
                case "uppercase": result = FullUpperCase(result); break;
                case "lowercase": result = result.ToLowerInvariant(); break;
                case "capitalize": result = Capitalize(result); break;
                case "full-width": result = FullWidth(result); break;
                case "full-size-kana": result = FullSizeKana(result); break;
                // 'none' suppresses the rest, per the grammar's 'none' winning alone.
                case "none": return text;
            }
        }
        return result;
    }

    /// <summary>'text-transform: full-size-kana' (CSS Text 4 §6.1.1): the nine small
    /// kana letters map to their full-size counterparts. It is a plain code-point
    /// mapping, so no font feature is involved.</summary>
    private static string FullSizeKana(string text)
    {
        if (text.IndexOfAny(SmallKanaChars) < 0) return text;
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
            sb.Append(SmallKanaToFullSize.TryGetValue(c, out var mapped) ? mapped : c);
        return sb.ToString();
    }

    private static readonly char[] SmallKanaChars =
        ['\u30A1','\u30A3','\u30A5','\u30A7','\u30A9','\u30E3','\u30E5','\u30E7','\u30EE','\u30F5','\u30F6','\u30F7','\u30F8','\u30F9','\u30FA'];

    private static readonly Dictionary<char, char> SmallKanaToFullSize = new()
    {
        ['\u30A1'] = '\u30A2',
        ['\u30A3'] = '\u30A4',
        ['\u30A5'] = '\u30A6',
        ['\u30A7'] = '\u30A8',
        ['\u30A9'] = '\u30AA',
        ['\u30E3'] = '\u30E4',
        ['\u30E5'] = '\u30E6',
        ['\u30E7'] = '\u30E8',
        ['\u30EE'] = '\u30EF',
        ['\u30F5'] = '\u30AB',
        ['\u30F6'] = '\u30B1',
        ['\u30F7'] = '\u30EF',
        ['\u30F8'] = '\u30A4',
        ['\u30F9'] = '\u30A8',
        ['\u30FA'] = '\u30AA',
    };

    /// <summary>
    /// Unicode full case mapping for the characters .NET maps 1:1 but the spec
    /// expands (ß→SS, ligatures, digraphs); CSS Text 3 §5.4.
    /// </summary>
    private static readonly Dictionary<char, string> FullUpperSpecials = new()
    {
        ['ß'] = "SS",
        ['ŉ'] = "ʼN",
        // The digraph/trigraph letters have PRECOMPOSED capitals (measured in the
        // reference engine: ǆ -> Ǆ, ǉ -> Ǉ, ǌ -> Ǌ, ǲ -> Ǳ), so they must not be
        // expanded into separate letters. 'ȷ' (dotless j) has no capital at all and
        // is left alone, which is also what the reference engine does.
        ['ǅ'] = "Ǆ", ['ǆ'] = "Ǆ",
        ['ǈ'] = "Ǉ", ['ǉ'] = "Ǉ",
        ['ǋ'] = "Ǌ", ['ǌ'] = "Ǌ",
        ['ǰ'] = "J̌",
        ['ﬀ'] = "FF", ['ﬁ'] = "FI", ['ﬂ'] = "FL", ['ﬃ'] = "FFI", ['ﬄ'] = "FFL", ['ﬅ'] = "ST", ['ﬆ'] = "ST",
        ['ﬗ'] = "MB",
    };

    private static string UpperChar(char c) =>
        FullUpperSpecials.TryGetValue(c, out var full) ? full : char.ToUpperInvariant(c).ToString();

    private static string FullUpperCase(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
            sb.Append(FullUpperSpecials.TryGetValue(c, out var full) ? full : char.ToUpperInvariant(c));
        return sb.ToString();
    }

    /// <summary>
    /// capitalize per CSS Text 3 §5.4.3: only the first cased character of each
    /// word changes; word boundaries approximate UAX#29 (ExtendNumLet like ' or _
    /// joins, MidLetter/MidNumLet like . , : ; join between letters, dashes and
    /// whitespace split). "o'clock" → "O'clock", "hot-dog" → "Hot-Dog".
    /// </summary>
    private static string Capitalize(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            char prev = i > 0 ? text[i - 1] : '\0';
            char prevPrev = i > 1 ? text[i - 2] : '\0';
            if (char.IsLetter(c) && (i == 0 || StartsNewWord(prevPrev, prev, c)))
                sb.Append(UpperChar(c));
            else
                sb.Append(c);
        }
        return sb.ToString();
    }

    private static bool StartsNewWord(char prevPrev, char prev, char next)
    {
        if (char.IsWhiteSpace(prev)) return true;
        // Only this small joining family keeps a letter inside the current word.
        // Measured in Edge: "a.b"/"foo.bar"/"a,b"/"a:b"/"a;b"/"a-b"/"a–b"/"a—b"/
        // "a/b"/"a\"b"/"a!b"/"a?b"/"a(b" all start a NEW word (so "a.b" -> "A.B"),
        // while "a·b" -> "A·b", "don’t" -> "Don’t", "o'clock" -> "O'clock" and
        // "ab_cd" -> "Ab_cd" do not.
        if (prev is '\'' or '’' or 'ʼ' or '·' or '‧' or '״')
            // UAX#29 WB6/WB7: a quote or middle dot joins only between letters, so a
            // leading one is still a separator ("'quick" -> "'Quick").
            return !(IsWordLetter(prevPrev) && IsWordLetter(next));
        // Underscore is ExtendNumLet and always joins.
        if (prev == '_') return false;
        // A letter or digit continues the current word, so a letter right after a
        // digit is not word-initial ("2fast" -> "2fast", matching Chrome).
        if ((IsWordLetter(prev) || char.IsDigit(prev)) && IsWordLetter(next)) return false;
        if (char.IsDigit(prev) && char.IsDigit(next)) return false;
        return true;
    }

    /// <summary>UAX#29 ALetter is wider than <see cref="char.IsLetter"/>: it includes
    /// letter-numerals, which is why "Ⅷb" keeps its lower-case b in the reference
    /// engine (the Roman numeral is already the word's first letter).</summary>
    private static bool IsWordLetter(char c) =>
        char.IsLetter(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.LetterNumber;

    private static string FullWidth(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
            sb.Append(c == ' ' ? '　' : c is >= '!' and <= '~' ? (char)(c + 0xFEE0) : c);
        return sb.ToString();
    }

    // ------------------------------------------------------------------
    // font-variant-caps synthesis (CSS Fonts 4 §3.5.1): lower-case letters
    // are upper-cased and painted at a reduced size so the synthesized
    // capitals match the font's x-height, like Chromium's
    // GetSmallCapsFontData: scale = clamp(xHeight / capHeight, 0.65, 0.8).
    // all-small-caps also scales upper-case letters. Runs are split so each
    // segment carries its own resolved style, which flows through measuring,
    // breaking and painting alike.
    // ------------------------------------------------------------------

    private readonly Dictionary<ComputedStyle, ComputedStyle> _smallCapsStyles = new();

    /// <summary>
    /// Effective caps mode. The applier normalizes any caps keyword from
    /// font-variant onto font-variant-caps, so the longhand is the single
    /// source of truth and cascade order (e.g. a child's
    /// 'font-variant-caps: normal') wins over an inherited 'font-variant'.
    /// </summary>
    internal static string EffectiveCapsMode(ComputedStyle style)
    {
        var caps = style.FontVariantCaps;
        return string.IsNullOrEmpty(caps) ? "normal" : caps;
    }

    /// <summary>Which characters of a string the caps mode turns into small capitals.
    /// Measured against the reference engine (b225 §A): 'small-caps' and 'petite-caps' scale
    /// the lowercase only, 'all-small-caps'/'all-petite-caps' scale both cases, and 'unicase'
    /// is the mirror image — it scales the UPPERCASE and leaves the lowercase alone (the
    /// OpenType 'unic' feature renders capitals as small ones). 'titling-caps' scales nothing
    /// unless the face carries 'titl'.</summary>
    private static bool CapsIsSmallChar(char c, string mode) => mode switch
    {
        "small-caps" or "petite-caps" => char.IsLower(c),
        "unicase" => char.IsUpper(c),
        "all-small-caps" or "all-petite-caps" => char.IsLower(c) || char.IsUpper(c),
        _ => false,
    };

    /// <summary>
    /// The size a synthesized small capital is drawn at. The reference engine uses a constant
    /// 0.7 of the capital's own size — measured across five families at 100px, the ratio of the
    /// scaled advance to the full capital is 0.7001 for the proportional faces and exactly 0.7
    /// for Liberation Mono (60.02 → 42.02) and for 'monospace' (50 → 35). Deriving it from
    /// x-height/cap-height looks similar on text faces and is wrong everywhere else (it clamps
    /// to 0.8 on mono, giving 48 where the reference gives 42).
    /// </summary>
    public const float SmallCapsScale = 0.7f;

    private ComputedStyle SmallCapsStyle(ComputedStyle style)
    {
        if (!_smallCapsStyles.TryGetValue(style, out var small))
        {
            small = style.Clone();
            small.FontSize = style.FontSize * SmallCapsScale;
            _smallCapsStyles[style] = small;
        }
        return small;
    }

    /// <summary>Append one caps-mapped character, starting a new run when the
    /// synthesis size class changes mid-text.</summary>
    private void AppendCapsCharToRun(char c, ComputedStyle charStyle, LayoutText layoutText)
    {
        if (_startIndexText >= 0 && !ReferenceEquals(_pendingRunStyle, charStyle))
            FlushTextRun();
        AppendToRun(c, layoutText, charStyle);
    }

    private void AppendText(string text, ComputedStyle style, Element? element, LayoutText layoutText, bool isFirstLine)
    {
        // text-transform must apply before shaping so measurement, breaking and
        // painting all see the transformed glyphs (matching browser behavior).
        if (!string.IsNullOrEmpty(text))
            text = ApplyTextTransform(text, style.TextTransform);

        if (string.IsNullOrEmpty(text))
        {
            if (_data.Items.Count < _itemCountLimit)
                _data.Items.Add(MakeTextItem("", 0, 0, style, layoutText));
            return;
        }

        int length = text.Length;
        if (length > _itemCountLimit - _data.Items.Count - 1)
            length = Math.Max(0, _itemCountLimit - _data.Items.Count - 1);
        if (length == 0)
        {
            _data.Items.Add(MakeTextItem("", 0, 0, style, layoutText));
            return;
        }

        bool shouldCollapse = WhiteSpaceStyle.ShouldCollapseWhiteSpaces(style);
        bool shouldPreserveNewline = WhiteSpaceStyle.ShouldPreserveNewline(style);
        bool preserve = !shouldCollapse;

        // font-variant-caps synthesis operates on the post-transform text
        // (CSS Text 3: text-transform capitalizes first, the variant then
        // synthesizes on the result). 'font-synthesis-small-caps: none' — and the
        // shorthand's 'none' — stop the engine from inventing the small capitals at all,
        // which the reference engine shows by rendering the lowercase unchanged (b225 §A2).
        string capsMode = EffectiveCapsMode(style);
        bool capsActive = capsMode is not ("normal" or "titling-caps")
            && (style.FontSynthesis & FontSynthesisType.SmallCaps) != 0;
        ComputedStyle? smallStyle = null;

        // The element's own mask, if it has one, replaces each character at the point where the
        // text is read. Doing it here — before the switch below sorts the white space out — is what
        // makes a masked space un-collapsible and a masked line end un-breaking, which is how the
        // reference engine measures them.
        char mask = MaskGlyph(style);

        for (int i = 0; i < length; i++)
        {
            char c = text[i];
            if (mask != '\0')
            {
                if (c == '\r')
                {
                    // CRLF is one line end and therefore one glyph.
                    if (i + 1 < length && text[i + 1] == '\n') i++;
                }
                else if (char.IsHighSurrogate(c))
                {
                    // An astral character is one character, so it masks to one glyph and its
                    // trailing code unit goes with it.
                    if (i + 1 < length && char.IsLowSurrogate(text[i + 1])) i++;
                }
                else if (char.IsLowSurrogate(c))
                {
                    continue;   // consumed with the high surrogate before it
                }
                c = mask;
            }
            switch (c)
            {
                case '\n':
                    if (shouldPreserveNewline)
                    {
                        AppendControlItem('\n', TextItemType.kForcedLineBreak, element, isGenerated: false);
                    }
                    else
                    {
                        HandleCollapsibleSegmentBreak(style, element, layoutText);
                    }
                    break;
                case '\r':
                case '\f':
                    // Carriage return and form feed are ignored (except CRLF handled here).
                    if (c == '\r' && i + 1 < length && text[i + 1] == '\n')
                        continue;
                    break;
                case '\t':
                    AppendControlItem('\t', TextItemType.kFlowControl, element, isGenerated: false);
                    break;
                case '\u200B':
                    AppendControlItem('\u200B', TextItemType.kFlowControl, element, isGenerated: false);
                    break;
                case '\u202A': case '\u202B': case '\u202D': case '\u202E':
                case '\u2066': case '\u2067': case '\u2068':
                case '\u2069': case '\u202C':
                    AppendBidiControlItem(c, element);
                    break;
                case ' ':
                case '\u00A0':
                    if (shouldCollapse && !(c == '\u00A0'))
                    {
                        if (_pendingCollapsibleSpace)
                            break;
                        FlushTextRun();
                        _pendingCollapsibleSpace = true;
                        _pendingSpaceStyle = style;
                    }
                    else
                    {
                        // Preserved space or NBSP: part of the text run. Commit any
                        // pending collapsible space first so it is not lost.
                        CommitPendingSpace();
                        if (capsActive)
                            AppendCapsCharToRun(c, style, layoutText);
                        else
                            AppendToRun(c, layoutText, style);
                    }
                    break;
                default:
                    // A collapsible space that preceded this content must be
                    // emitted, not discarded, or adjacent words / inline elements
                    // run together (e.g. "10 14 20" painting as "101420").
                    CommitPendingSpace();
                    if (capsActive && CapsIsSmallChar(c, capsMode))
                    {
                        smallStyle ??= SmallCapsStyle(style);
                        string mapped = char.IsLower(c) ? UpperChar(c) : c.ToString();
                        foreach (char mc in mapped)
                            AppendCapsCharToRun(mc, smallStyle, layoutText);
                    }
                    else if (capsActive)
                        AppendCapsCharToRun(c, style, layoutText);
                    else
                        AppendCharacterToRun(c, layoutText, style);
                    break;
            }
        }
    }

    /// <summary>The mask glyph of a style, or 0 when the style shows its own characters. CSS Text
    /// Security in the one spelling the reference engine ships replaces <b>every</b> character the
    /// element shows — spaces, tabs, line ends, zero-width spaces, bidi controls and an astral
    /// character (one glyph per character, not per code unit) alike — and does it before the
    /// white-space machinery runs, so a masked run is exactly as wide as the same number of mask
    /// glyphs written out by hand and a masked newline breaks no line (all measured: 'a  b' costs
    /// four bullets in 'white-space: normal', 'a\tb' three in 'pre', 'a\r\nb' three, and
    /// 'a\u200Bb' three).</summary>
    private static char MaskGlyph(ComputedStyle? style)
    {
        var mode = style?.TextSecurity;
        return mode switch
        {
            "disc" => '\u2022',
            "circle" => '\u25E6',
            "square" => '\u25A0',
            _ => '\0',
        };
    }

    private static char MaskCharacter(char c, ComputedStyle? style)
    {
        var glyph = MaskGlyph(style);
        return glyph == '\0' ? c : glyph;
    }

    private void AppendToRun(char c, LayoutText? layoutText, ComputedStyle? style = null)
    {
        c = MaskCharacter(c, style ?? _pendingRunStyle);
        if (_startIndexText < 0)
        {
            _startIndexText = _text.Length;
            // Capture the style at the moment this run begins; it determines how
            // the run is shaped when flushed.
            _pendingRunStyle = style;
            if (layoutText != null)
                _lastLayoutText = layoutText;
        }
        else if (layoutText != null && !ReferenceEquals(layoutText, _lastLayoutText))
        {
            // A new text node's characters merged into the pending run; keep the
            // newest node's layout object so the flushed run maps to the correct
            // TextNode when painted.
            _lastLayoutText = layoutText;
        }
        _text.Append(c);
        _hasContent = true;
    }

    private void AppendCharacterToRun(char c, LayoutText? layoutText, ComputedStyle? style = null) => AppendToRun(c, layoutText, style);

    /// <summary>A segment break (newline in collapsible mode) is itself a collapsible space.</summary>
    private void HandleCollapsibleSegmentBreak(ComputedStyle style, Element? element, LayoutText layoutText)
    {
        // Segment breaks collapse to a space (or nothing if adjacent to other
        // whitespace); model as a collapsible space.
        if (_pendingCollapsibleSpace)
            return;
        FlushTextRun();
        _pendingCollapsibleSpace = true;
        _pendingSpaceStyle = style;
    }

    /// <summary>
    /// Emit a pending collapsible space as a single space run before subsequent
    /// non-space content. Collapsing keeps exactly one space (CSS white-space
    /// processing); dropping it entirely would run adjacent words or inline
    /// elements together.
    /// </summary>
    private void CommitPendingSpace()
    {
        if (!_pendingCollapsibleSpace)
            return;
        int offset = _text.Length;
        var masked = MaskCharacter(' ', _pendingSpaceStyle ?? _style);
        _text.Append(masked);
        _data.Items.Add(MakeTextItem(masked.ToString(), 1, offset, _pendingSpaceStyle ?? _style, _lastLayoutText ?? new LayoutText(null, masked.ToString())));
        _pendingCollapsibleSpace = false;
        _pendingSpaceStyle = null;
        _hasContent = true;
    }

    private void FlushTextRun()
    {
        if (_pendingCollapsibleSpace)
        {
            // Emit the pending collapsible space as its own trailing space run,
            // shaped with the style in effect where the space occurred.
            int offset = _text.Length;
            var maskedSpace = MaskCharacter(' ', _pendingSpaceStyle ?? _style);
            _text.Append(maskedSpace);
            _data.Items.Add(MakeTextItem(maskedSpace.ToString(), 1, offset, _pendingSpaceStyle ?? _style, _lastLayoutText ?? new LayoutText(null, maskedSpace.ToString())));
            _pendingCollapsibleSpace = false;
            _pendingSpaceStyle = null;
            _hasContent = true;
        }
        if (_startIndexText >= 0)
        {
            int end = _text.Length;
            string slice = _text.ToString(_startIndexText, end - _startIndexText);
            // Use the style captured when this run started, not the block's style,
            // so an inline run keeps its own font.
            AddTextRunSlicingFirstLetter(slice, _startIndexText, _pendingRunStyle ?? _style,
                _lastLayoutText ?? new LayoutText(null, slice));
            _startIndexText = -1;
            _pendingRunStyle = null;
            _hasContent = true;
        }
    }

    private bool _firstLetterApplied;

    /// <summary>
    /// Emit a text run, splitting off the block's first letter so that
    /// ::first-letter participates in measurement (CSS Pseudo-Elements 4 §3):
    /// leading whitespace is skipped and the first remaining character carries the
    /// merged pseudo-element style.
    /// </summary>
    private void AddTextRunSlicingFirstLetter(string slice, int startOffset, ComputedStyle style, LayoutText layoutText)
    {
        if (slice.Length == 0 || _firstLetterApplied || _block.HasGeneratedFirstLetter
            || _block.FirstLetterStyles is not { Count: > 0 })
        {
            _data.Items.Add(MakeTextItem(slice, slice.Length, startOffset, style, layoutText));
            return;
        }

        int letterIndex = 0;
        while (letterIndex < slice.Length && char.IsWhiteSpace(slice[letterIndex]))
            letterIndex++;
        if (letterIndex >= slice.Length)
        {
            _data.Items.Add(MakeTextItem(slice, slice.Length, startOffset, style, layoutText));
            return;
        }

        _firstLetterApplied = true;
        var letterStyle = Acrux.Core.Css.PseudoStyleMerger.Merge(style, _block.FirstLetterStyles) ?? style;
        var node = layoutText.Node;

        if (letterIndex > 0)
            AddPlainRun(slice[..letterIndex], startOffset, style, node);
        AddPlainRun(slice[letterIndex..(letterIndex + 1)], startOffset + letterIndex, letterStyle, node);
        if (letterIndex + 1 < slice.Length)
            AddPlainRun(slice[(letterIndex + 1)..], startOffset + letterIndex + 1, style, node);
    }

    private void AddPlainRun(string text, int offset, ComputedStyle style, Node? node)
    {
        _data.Items.Add(MakeTextItem(text, text.Length, offset, style, new LayoutText(node, text)));
    }

    private ComputedStyle? _lastStyle;
    private LayoutText? _lastLayoutText;

    private InlineItem MakeTextItem(string slice, int length, int startOffset, ComputedStyle style, LayoutText layoutText)
    {
        _lastStyle = style;
        _lastLayoutText = layoutText;
        var textType = style.Display == DisplayType.ListItem && startOffset == 0 ? TextItemType.kSymbolMarker : TextItemType.kNormal;
        return new InlineItem(InlineItem.InlineItemType.Text, startOffset, startOffset + length,
            layoutText.Node as Element, slice, layoutText)
        {
            TextType = textType,
            BidiLevel = _bidiLevel,
            // A text item's DOM node is a TextNode, not an Element, so
            // Element?.ComputedStyle is null and Style() would fall back to a
            // default 16px ComputedStyle. That desyncs shaping (measures at 16px)
            // from painting (uses the inherited size), making glyphs overlap.
            // Carry the resolved inherited style explicitly.
            StyleOverride = style,
        };
    }

    /// <summary>Collapse trailing collapsible spaces at the end of the block.</summary>
    private void ExitBlock()
    {
        FlushTextRun();
    }

    public string GetText() => _text.ToString();

    public String GetTextUntrimmed() => _text.ToString();

    public bool IsAtEndOfParagraph() => _isAtEndOfParagraph;

    public IEnumerable<InlineItem> Items() => _data.Items;
}