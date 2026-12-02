using System.Text;
using SkiaSharp;
using Acrux.Core.Dom;
using Acrux.Core.Css.ElementStyles;
using CurrentColorSlot = Acrux.Core.Dom.ComputedStyle.CurrentColorSlot;

namespace Acrux.Core.Css.Resolver;

/// <summary>
/// Prism CSS engine: shared, stateless property-value application.
/// Parses a single CSS declaration value onto a ComputedStyle. Used by both the
/// legacy string cascade and the property-id cascade so all engines share one
/// implementation of every supported property.
/// </summary>
public static class CssPropertyApplier
{
    /// <summary>Whether |value| is one of |allowed|, compared without case as CSS keywords are.</summary>
    internal static bool IsOneOfLower(string value, params string[] allowed)
    {
        var text = value.Trim();
        foreach (var word in allowed)
            if (text.Equals(word, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>An &lt;angle&gt; written as a number with one of the four units CSS Values 4 gives
    /// it — the shape 'image-orientation: 90deg' and 'flip' beside it are made of.</summary>
    internal static bool IsImageOrientationAngle(string value)
    {
        var text = CollapseSpace(value).ToLowerInvariant();
        foreach (var unit in new[] { "deg", "grad", "rad", "turn" })
        {
            if (!text.EndsWith(unit, StringComparison.Ordinal)) continue;
            var number = text[..^unit.Length].Trim();
            if (number.Length > 0 && double.TryParse(number, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out _)) return true;
        }
        return false;
    }

    /// <summary>CSS Touch Action §6: 'auto', 'none' and 'manipulation' each stand alone, and the
    /// pan keywords combine freely. The reference engine prints the authored list in the order it
    /// was written (measured: 'pan-x pinch-zoom'), so this only checks the shape and re-spells it.</summary>
    /// <summary>The echo surface's spelling of 'touch-action': the same reader the grammar uses, so
    /// a stored value and an accepted one cannot disagree.</summary>
    public static string? CanonicalTouchActionForEcho(string value) => CanonicalTouchAction(value);

    internal static string? CanonicalTouchAction(string value)
    {
        var words = CollapseSpace(value).ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return null;
        string[] standalone = { "auto", "none", "manipulation" };
        string[] combinable = { "pan-x", "pan-left", "pan-right", "pan-up", "pan-down", "pan-y", "pinch-zoom" };
        if (words.Length == 1)
            return standalone.Contains(words[0]) || combinable.Contains(words[0]) ? words[0] : null;
        if (words.Any(w => standalone.Contains(w))) return null;
        if (!words.All(w => combinable.Contains(w))) return null;
        if (words.Length != words.Distinct().Count()) return null;
        // CSS Pointer Events 2 §3.4 as this engine reads it: the two directions of an axis are the
        // axis, so a list that names both of them — or an axis beside one of its directions — says
        // the same thing twice and is no value (measured: 'pan-left pan-right', 'pan-x pan-left'
        // and 'pan-up pan-down' each fall while 'pan-x pan-y' stands). What is left prints in one
        // order whichever way the page wrote it ('pinch-zoom pan-x' reads 'pan-x pinch-zoom').
        var groups = new Dictionary<string, string>
        {
            ["pan-x"] = "x", ["pan-left"] = "x", ["pan-right"] = "x",
            ["pan-y"] = "y", ["pan-up"] = "y", ["pan-down"] = "y",
            ["pinch-zoom"] = "zoom",
        };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var word in words)
            if (!seen.Add(groups[word])) return null;
        string[] order = { "pan-x", "pan-y", "pinch-zoom", "pan-left", "pan-right", "pan-up", "pan-down" };
        return string.Join(' ', words.OrderBy(w => Array.IndexOf(order, w)).ToArray());
    }

    /// <summary>CSS Painting Order: the three paint types in any order, each at most once. The
    /// reference engine prints the shortest prefix of the authored list that leaves the rest in the
    /// default order (fill, stroke, markers), and always keeps one word — so 'stroke fill markers'
    /// prints 'stroke', 'markers stroke fill' prints 'markers stroke', the default written out
    /// prints 'fill', and 'normal' prints 'normal' (measured, all four).</summary>
    internal static string? CanonicalPaintOrder(string value)
    {
        var text = CollapseSpace(value).ToLowerInvariant();
        if (text == "normal") return "normal";
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is 0 or > 3) return null;
        string[] order = { "fill", "stroke", "markers" };
        if (words.Any(w => !order.Contains(w)) || words.Length != words.Distinct().Count())
            return null;
        // The whole order the page means: what it named, then whatever is left in the default
        // order. 'markers stroke' and 'markers stroke fill' are the same order, and so both print
        // the shorter of the two — which is also why this has to be idempotent, since the echo runs
        // through here before the applier does.
        var full = words.ToList();
        full.AddRange(order.Where(o => !full.Contains(o)));
        for (int take = 1; take <= full.Count; take++)
        {
            var prefix = full.Take(take).ToList();
            var completed = prefix.Concat(order.Where(o => !prefix.Contains(o))).ToList();
            if (completed.SequenceEqual(full)) return string.Join(' ', prefix);
        }
        return string.Join(' ', full);
    }

    /// <summary>The value text with its runs of whitespace reduced to single spaces, which is how a
    /// two-word value is compared whatever spacing the page put between the words.</summary>
    private static string CollapseSpace(string value) =>
        string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Scrollbar-color &lt;thumb&gt; &lt;track&gt; ("auto" resets a slot).</summary>

    /// <summary>One value of the sizing family (CSS Sizing 3 §5.1/§6.2). 'none', 'stretch' and its
    /// prefixed spelling constrain nothing, so they lay out as 'auto' does — but they are three
    /// different words on the computed surface, and which of them a property takes is decided by
    /// that property's grammar, not here. The axis matters to 'calc-size()': the reference engine
    /// resolves a call on the content axes but constrains with it on the min/max axes, so the
    /// property this value belongs to is read alongside it.</summary>
    private static Length ParseSizingValue(ComputedStyle style, string value) =>
        ParseSizingValue(style, value, CalcSizeAxis.Content);

    private static Length ParseSizingValue(ComputedStyle style, string value, CalcSizeAxis axis) =>
        SizingKeywordLength.For(value) ?? ParseCalcSizeValue(style, value, axis) ?? Length.Parse(value);

    /// <summary>Whether a 'calc-size()' value on a maximum asks for the layout's own size — a basis
    /// of 'auto'/'stretch' (or an intrinsic keyword) with 'size' left standing in the expression.
    /// The reference engine drops such a declaration outright: the maximum answers 'none' and the
    /// echo is empty, so the caller must not apply it (measured, b330).</summary>
    private static bool MaxAxisCalcSizeAsksLayout(string value) =>
        value.IndexOf("calc-size(", StringComparison.OrdinalIgnoreCase) >= 0
        && CssValueGrammar.TrySplitCalcSize(value.Trim(), out var head, out var expression)
        && (head.Equals("auto", StringComparison.OrdinalIgnoreCase)
            || head.Equals("stretch", StringComparison.OrdinalIgnoreCase)
            || ShorthandExpander.IsIntrinsicBasisKeyword(head))
        && expression.Contains("size", StringComparison.OrdinalIgnoreCase);
    /// <summary>Which sizing axis a 'calc-size()' sits on. The reference engine reads a call
    /// differently on each (measured, b330): a length basis is priced into a number on the content
    /// axes but carried whole on the min/max axes, and an 'auto'-basis call is resolved on the
    /// content axes, kept on the min axes and dropped on the max axes.</summary>
    internal enum CalcSizeAxis { Content, Minimum, Maximum }

    public static void ApplyScrollbarColors(ComputedStyle style, string value)
    {
        var parts = ShorthandExpander.SplitShorthand(value);
        if (parts.Count == 0) return;

        // 'currentcolor' is the element's own colour, which the cascade has not necessarily settled
        // by the time this runs, so the slot is booked and StyleAdjuster fills it after inheritance.
        string thumb = parts[0].Trim(), track = parts.Count >= 2 ? parts[1].Trim() : thumb;
        style.ScrollbarThumbColor = thumb == "auto" ? null : ColorParser.Parse(thumb, style);
        style.ScrollbarTrackColor = track == "auto" ? null : ColorParser.Parse(track, style);
        if (thumb.Equals("currentcolor", StringComparison.OrdinalIgnoreCase))
            style.CurrentColorSlots |= (uint)ComputedStyle.CurrentColorSlot.ScrollbarThumb;
        else style.CurrentColorSlots &= ~(uint)ComputedStyle.CurrentColorSlot.ScrollbarThumb;
        if (track.Equals("currentcolor", StringComparison.OrdinalIgnoreCase))
            style.CurrentColorSlots |= (uint)ComputedStyle.CurrentColorSlot.ScrollbarTrack;
        else style.CurrentColorSlots &= ~(uint)ComputedStyle.CurrentColorSlot.ScrollbarTrack;
    }

    /// <summary>CSS Values 4 §11.1: 'calc-size()' asks what the property's size would be worth once
    /// its expression has read the word 'size'. This engine cannot yet work an expression around
    /// 'size' out, and the answer must not be the zero an unread expression gives: a call whose whole
    /// expression says nothing more than 'size' is worth exactly the size written in front of the
    /// comma (measured: 'width: calc-size(100px, size)' is 100px and 'calc-size(auto, size)' is the
    /// width a box with no 'width' was given), and every other call leaves the box with that same
    /// size rather than with nothing (measured: 'calc-size(auto, size + 20px)' is 20px where the
    /// arithmetic is priced — the arithmetic around 'size' is the gap #316 records).</summary>
    private static Length? ParseCalcSizeValue(ComputedStyle style, string value, CalcSizeAxis axis)
    {
        if (value.IndexOf("calc-size(", StringComparison.OrdinalIgnoreCase) < 0) return null;
        if (!CssValueGrammar.TrySplitCalcSize(value.Trim(), out var head, out var expression))
            return null;
        // On the constraining axes the reference engine never resolves the word 'size' to a number.
        // A minimum keeps the whole call symbolic and prices its font-relative constants in this
        // element's own font (measured, b330: 'min-height: calc-size(auto, size + 1em)' keeps
        // 'size' and prices '1em' to '16px'; 'min-height: calc-size(50px, size)' stays
        // 'calc-size(50px, size)') — a definite basis is not resolved on a minimum. A maximum whose
        // basis is the layout's own size is no value at all: the reference drops it (echo '',
        // comp 'none'), while a maximum with a definite basis stays symbolic
        // ('max-height: calc-size(50px, size)').
        if (axis is CalcSizeAxis.Minimum or CalcSizeAxis.Maximum)
        {
            bool basisNeedsLayout = head.Equals("auto", StringComparison.OrdinalIgnoreCase)
                || head.Equals("stretch", StringComparison.OrdinalIgnoreCase)
                || ShorthandExpander.IsIntrinsicBasisKeyword(head);
            if (axis is CalcSizeAxis.Maximum && basisNeedsLayout)
                return AutoLength.Instance;
            return new CalcSizeLength(head, PriceCalcSizeConstants(expression, style));
        }
        // On the content axes a call whose whole expression says nothing more than 'size' is worth
        // exactly the size written in front of the comma when that basis is a length (measured:
        // 'width: calc-size(100px, size)' is 100px); an 'auto'/'stretch'/intrinsic basis is the
        // size the layout produces, which this path resolves below.
        if (expression.Equals("size", StringComparison.OrdinalIgnoreCase)
            && !head.Equals("auto", StringComparison.OrdinalIgnoreCase)
            && !head.Equals("stretch", StringComparison.OrdinalIgnoreCase)
            && !ShorthandExpander.IsIntrinsicBasisKeyword(head))
            return Length.Parse(head) ?? AutoLength.Instance;
        // A basis written as a length prices its own 'size' at that length, so the arithmetic around
        // it can be read as one calc-sum here (CSS Values 4 §11.1, measured:
        // 'width: calc-size(100px, size + 10px)' is 110px, where leaving the 'size' unread fell back
        // to the auto size).
        if (!head.Equals("auto", StringComparison.OrdinalIgnoreCase)
            && !head.Equals("stretch", StringComparison.OrdinalIgnoreCase)
            && !ShorthandExpander.IsIntrinsicBasisKeyword(head))
        {
            var priced = Length.Parse(head) ?? AutoLength.Instance;
            if (priced is not AutoLength)
            {
                var substituted = System.Text.RegularExpressions.Regex.Replace(
                    expression, @"\bsize\b", priced.ToString(),
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var whole = substituted.StartsWith("calc(", StringComparison.OrdinalIgnoreCase)
                    ? substituted : "calc(" + substituted + ")";
                if (Length.Parse(whole) is { } sum && sum is not AutoLength) return sum;
            }
        }
        // An expression that never says 'size' does not ask the question at all, so the call is
        // worth exactly what the expression says (measured: 'height: calc-size(auto, 20px)' is
        // 20px).
        if (!expression.Contains("size", StringComparison.OrdinalIgnoreCase))
        {
            var whole = expression.StartsWith("calc(", StringComparison.OrdinalIgnoreCase)
                ? expression : "calc(" + expression + ")";
            return Length.Parse(whole) ?? AutoLength.Instance;
        }
        // An 'auto'/'stretch'/intrinsic basis leaves the word 'size' standing on the content axes,
        // so the call is carried whole with its constant terms priced in this element's own font
        // and 'size' left as a term. Only the expression is priced — the whole call is rebuilt
        // from the basis beside it, so the printed form is 'calc-size(auto, 16px + size)' and not
        // a call nested inside itself.
        return new CalcSizeLength(head, PriceCalcSizeConstants(expression, style));
    }

    /// <summary>Price the constant terms of a 'calc-size()' expression in this element's own font
    /// (CSS Values 4 §11.1), leaving the word 'size' and any percentage for the computed surface:
    /// 'size + 1em' becomes '16px + size' and '1em + 4px + size' becomes '16px + 4px + size'
    /// (measured, both). What comes back is an expression the printer reads back unchanged.</summary>
    private static string PriceCalcSizeConstants(string expression, ComputedStyle style)
    {
        float root = style.RootFontSize > 0 ? style.RootFontSize : 16f;
        var tokens = SplitTopLevelWords(expression);
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (!token.Contains("em", StringComparison.OrdinalIgnoreCase)) continue;
            if (Length.Parse(token) is not { } fontRelative) continue;
            var px = fontRelative.ToPixels(style.FontSize > 0 ? style.FontSize : 16f, root,
                style.ComputedViewportWidth, style.ComputedViewportHeight);
            if (float.IsNaN(px)) continue;
            tokens[i] = Acrux.Core.Dom.Animations.CssValueTokenizer.Num(px) + "px";
        }
        return string.Join(" ", tokens);
    }

    public static void Apply(ComputedStyle style, string name, string value)
    {
    // Logical box properties are also queued so StyleAdjuster can re-map them once
    // 'direction' is final; the first mapping below still gives the LTR answer.
    if (IsLogicalBoxProperty(name))
        QueueLogicalProperty(style, name, value);
    // Font-relative units inside these values resolve against this element's
    // own font (CSS Values 4 §6.3); the style argument carries it.
    using var _fontUnitScope = FontUnitContext.Use(style);
    // The properties this engine reads, validates and echoes but does not consume are stored by
    // one table (Acrux.Core.Css.Resolver.EchoedProperties), which is also their grammar: a value
    // the table cannot read leaves the property exactly as it was, the way a refused declaration
    // does everywhere else.
    if (Acrux.Core.Css.Resolver.EchoedProperties.Find(name) is { } echoedProperty)
    {
        if (echoedProperty.Normalize(value) is { } echoed)
            style.SetEchoed(echoedProperty.Name, echoed);
        return;
    }
    try
    {
        switch (name)
        {
            case "width": style.Width = ParseSizingValue(style, value); break;
            case "height": style.Height = ParseSizingValue(style, value); break;
            case "min-width": style.MinWidth = ParseSizingValue(style, value, CalcSizeAxis.Minimum); break;
            case "min-height": style.MinHeight = ParseSizingValue(style, value, CalcSizeAxis.Minimum); break;
            case "max-width":
                if (MaxAxisCalcSizeAsksLayout(value)) break;
                style.MaxWidth = ParseSizingValue(style, value, CalcSizeAxis.Maximum); break;
            case "max-height":
                if (MaxAxisCalcSizeAsksLayout(value)) break;
                style.MaxHeight = ParseSizingValue(style, value, CalcSizeAxis.Maximum); break;
            // Logical sizing properties map to the physical ones for the
            // horizontal writing modes the engine supports (CSS Logical §1.2).
            case "inline-size": style.Width = ParseSizingValue(style, value); break;
            case "block-size": style.Height = ParseSizingValue(style, value); break;
            case "min-inline-size": style.MinWidth = ParseSizingValue(style, value, CalcSizeAxis.Minimum); break;
            case "min-block-size": style.MinHeight = ParseSizingValue(style, value, CalcSizeAxis.Minimum); break;
            case "max-inline-size":
                if (MaxAxisCalcSizeAsksLayout(value)) break;
                style.MaxWidth = ParseSizingValue(style, value, CalcSizeAxis.Maximum); break;
            case "max-block-size":
                if (MaxAxisCalcSizeAsksLayout(value)) break;
                style.MaxHeight = ParseSizingValue(style, value, CalcSizeAxis.Maximum); break;
            case "display": ApplyDisplay(style, value); break;
            case "position": style.Position = ParsePosition(value); break;
            case "float": style.Float = ParseFloat(value); break;
            case "clear": style.Clear = ParseClear(value); break;
            case "margin":
                ParseShorthand4(value, out var mt, out var mr, out var mb, out var ml);
                style.MarginTop = mt; style.MarginRight = mr; style.MarginBottom = mb; style.MarginLeft = ml;
                break;
            case "margin-top": style.MarginTop = Length.Parse(value); break;
            case "margin-bottom": style.MarginBottom = Length.Parse(value); break;
            case "margin-left": style.MarginLeft = Length.Parse(value); break;
            case "margin-right": style.MarginRight = Length.Parse(value); break;
            case "margin-block": ParseShorthand2(value, out var mbt, out var mbb); style.MarginTop = mbt; style.MarginBottom = mbb; break;
            case "margin-inline": ParseShorthand2(value, out var mil, out var mir); SetMarginSide(style, InlineStartSide(style), mil); SetMarginSide(style, InlineEndSide(style), mir); break;
            case "margin-block-start": style.MarginTop = Length.Parse(value); break;
            case "margin-block-end": style.MarginBottom = Length.Parse(value); break;
            case "margin-inline-start": SetMarginSide(style, InlineStartSide(style), Length.Parse(value)); break;
            case "margin-inline-end": SetMarginSide(style, InlineEndSide(style), Length.Parse(value)); break;
            case "padding":
                ParseShorthand4(value, out var pt, out var pr, out var pb, out var pl);
                style.PaddingTop = pt; style.PaddingRight = pr; style.PaddingBottom = pb; style.PaddingLeft = pl;
                break;
            case "padding-top": style.PaddingTop = Length.Parse(value); break;
            case "padding-bottom": style.PaddingBottom = Length.Parse(value); break;
            case "padding-left": style.PaddingLeft = Length.Parse(value); break;
            case "padding-right": style.PaddingRight = Length.Parse(value); break;
            case "padding-block": ParseShorthand2(value, out var pbt, out var pbb); style.PaddingTop = pbt; style.PaddingBottom = pbb; break;
            case "padding-inline": ParseShorthand2(value, out var pil, out var pir); SetPaddingSide(style, InlineStartSide(style), pil); SetPaddingSide(style, InlineEndSide(style), pir); break;
            case "padding-block-start": style.PaddingTop = Length.Parse(value); break;
            case "padding-block-end": style.PaddingBottom = Length.Parse(value); break;
            case "padding-inline-start": SetPaddingSide(style, InlineStartSide(style), Length.Parse(value)); break;
            case "padding-inline-end": SetPaddingSide(style, InlineEndSide(style), Length.Parse(value)); break;
            case "color": style.Color = ColorParser.Parse(value, style); MarkCurrentColor(style, CurrentColorSlot.OwnColor, value); break;
            case "accent-color":
                // 'auto' is a keyword, so it reads the same in any case (CSS UI 4 §3.8).
                style.AccentColor = IsAutoKeyword(value) ? null : ColorParser.Parse(value, style);
                MarkCurrentColor(style, CurrentColorSlot.Accent, value);
                break;
            case "caret-color": style.CaretColor = IsAutoKeyword(value) ? null : ColorParser.Parse(value, style); MarkCurrentColor(style, CurrentColorSlot.Caret, value); break;
            // CSS UI 4 §4.3: 'caret-shape' is the keyword pair, and a platform that draws one
            // caret still keeps the authored one for the computed surface and for scripts.
            case "caret-shape": { var caretShape = value.Trim().ToLowerInvariant();
                    if (caretShape is "auto" or "bar" or "block" or "underscore") style.CaretShape = caretShape; break; }
            // CSS Scroll Snap 1 §6.1: the two four-sided scroll insets, whose initial is zero and
            // which take negative lengths but no percentages.
            case "scroll-margin-top": SetScrollInset(style, value, 0); break;
            case "scroll-margin-right": SetScrollInset(style, value, 1); break;
            case "scroll-margin-bottom": SetScrollInset(style, value, 2); break;
            case "scroll-margin-left": SetScrollInset(style, value, 3); break;
            case "scroll-padding-top": SetScrollInset(style, value, 4); break;
            case "scroll-padding-right": SetScrollInset(style, value, 5); break;
            case "scroll-padding-bottom": SetScrollInset(style, value, 6); break;
            case "scroll-padding-left": SetScrollInset(style, value, 7); break;
            // The logical edges of the same two insets (CSS Scroll Snap 1 §6.1, CSS Logical 1 §4):
            // the block pair is the top and bottom edge, and the inline pair is the left and right
            // one that 'direction' picks — the same edge-not-side rule the margins obey, so these
            // four names are queued for replay once 'direction' is final.
            case "scroll-margin-block-start": SetScrollInset(style, value, 0); break;
            case "scroll-margin-block-end": SetScrollInset(style, value, 2); break;
            case "scroll-margin-inline-start": SetScrollInset(style, value, InlineStartSide(style) == "right" ? 1 : 3); break;
            case "scroll-margin-inline-end": SetScrollInset(style, value, InlineEndSide(style) == "right" ? 1 : 3); break;
            case "scroll-padding-block-start": SetScrollInset(style, value, 4); break;
            case "scroll-padding-block-end": SetScrollInset(style, value, 6); break;
            case "scroll-padding-inline-start": SetScrollInset(style, value, InlineStartSide(style) == "right" ? 5 : 7); break;
            case "scroll-padding-inline-end": SetScrollInset(style, value, InlineEndSide(style) == "right" ? 5 : 7); break;

            // Standard scrollbar properties.
            case "scrollbar-width":
                style.ScrollbarWidth = value.Trim() switch
                {
                    "thin" => ScrollbarWidthType.Thin,
                    "none" => ScrollbarWidthType.None,
                    _ => ScrollbarWidthType.Auto,
                };
                break;
            case "scrollbar-color":
                ApplyScrollbarColors(style, value);
                break;
            case "scrollbar-gutter":
                // The grammar has already rejected anything but 'auto', 'stable' and
                // 'stable both-edges'; the two words arrive in whatever spacing the page used, and a
                // lone 'both-edges' never reaches here because it is no value at all (measured).
                style.ScrollbarGutter = CollapseSpace(value).ToLowerInvariant() switch
                {
                    "stable" => ScrollbarGutterType.Stable,
                    "stable both-edges" => ScrollbarGutterType.BothEdges,
                    _ => ScrollbarGutterType.Auto,
                };
                break;
            case "color-scheme":
                // The declared value is the canonical scheme list and is NOT inherited (CSS Color
                // Adjustment 1 §5.2, measured: an element whose root says 'light dark' still answers
                // 'normal' for itself). What the descendants of that element see is a separate fact —
                // the used scheme, which 'light-dark()' chooses between — so the two are stored
                // apart: ColorScheme for the surfaces a page reads, EffectiveColorScheme for paint.
                style.ColorScheme = CssValueGrammar.CanonicalColorScheme(value) ?? "normal";
                style.EffectiveColorScheme = style.ColorScheme;
                break;
            // '-webkit-appearance' is an alias, not a second property: measured in the reference
            // engine, writing it changes the computed 'appearance' and the CSSOM normalises
            // cssText to the unprefixed name. What a control paints as is not in CSS at all —
            // it comes from ComputedStyle.NativeThemeFamily, which the element itself carries.
            case "appearance": case "-webkit-appearance":
                style.Appearance = value.ToLowerInvariant();
                break;
            case "forced-color-adjust": style.ForcedColorAdjust = ParseForcedColorAdjust(value); break;
            case "background": ParseBackgroundShorthand(value, style); break;
            case "background-color":
                style.BackgroundColor = ColorParser.Parse(value, style);
                MarkCurrentColor(style, CurrentColorSlot.Background, value);
                break;
            case "background-image":
                style.BackgroundImage = ParseImageLayerList(value);
                break;
            case "background-repeat":
                // The grammars of the background longhands are checked before anything is
                // written: a value the grammar does not read is a parse error, and a parse
                // error leaves the element on the value the cascade gave it before (measured:
                // 'background-repeat: repeat-x no-repeat' keeps the earlier 'round').
                if (!ShorthandExpander.IsBackgroundRepeatValue(value)) break;
                // Always a list, even for one layer: the two axes of 'space round' survive only in
                // a pair, and the scalar field has room for one axis (measured: the reference
                // engine reads that value back as 'space round', not as 'space').
                style.BackgroundRepeatLayers = ParseBackgroundLayerList(value, ParseOneBackgroundRepeatPair, always: true);
                style.BackgroundRepeat = FoldRepeatPair(ParseOneBackgroundRepeatPair(FirstBackgroundLayer(value)));
                break;
            case "background-position":
                if (!ShorthandExpander.IsBackgroundPositionValue(value)) break;
                ApplyBackgroundPositionLonghand(value, style);
                break;
            case "background-position-x":
                if (!ShorthandExpander.IsBackgroundPositionAxisValue(value, horizontal: true)) break;
                ApplyBackgroundPositionAxisLonghand(value, style, horizontal: true);
                break;
            case "background-position-y":
                if (!ShorthandExpander.IsBackgroundPositionAxisValue(value, horizontal: false)) break;
                ApplyBackgroundPositionAxisLonghand(value, style, horizontal: false);
                break;
            case "background-size":
                if (!ShorthandExpander.IsBackgroundSizeValue(value)) break;
                ParseBackgroundSize(FirstBackgroundLayer(value), style);
                style.BackgroundSizeLayers = ParseBackgroundLayerList(value, ParseOneBackgroundSize);
                break;
            case "background-attachment":
                if (!ShorthandExpander.IsBackgroundAttachmentValue(value)) break;
                style.BackgroundAttachment = ParseBackgroundAttachment(FirstBackgroundLayer(value));
                style.BackgroundAttachmentLayers = ParseBackgroundLayerList(value, ParseBackgroundAttachment);
                break;
            case "background-clip":
                if (!ShorthandExpander.IsBackgroundBoxValue(value, allowText: true)) break;
                style.BackgroundClip = value.ToLowerInvariant();
                style.BackgroundClipLayers = ParseBackgroundLayerList(value, s => s.ToLowerInvariant());
                break;
            case "background-origin":
                if (!ShorthandExpander.IsBackgroundBoxValue(value, allowText: false)) break;
                style.BackgroundOrigin = value.ToLowerInvariant();
                style.BackgroundOriginLayers = ParseBackgroundLayerList(value, s => s.ToLowerInvariant());
                break;
            case "background-blend-mode": style.BackgroundBlendMode = ParseBackgroundBlendMode(value); break;
            case "text-align": ApplyTextAlign(style, value); break;
            case "text-align-last": style.TextAlignLast = ParseTextAlignLast(value); break;
            case "text-decoration":
                // The reader below takes each token on its own, which is how a value the grammar
                // refuses — a line list broken by a colour, 'underline red overline' — would still
                // reach the style from a sheet, where the property set lets a decoded value list
                // past its own gate. The reference engine drops that declaration (measured: the
                // element computes no line at all), so the read site asks the same question.
                if (CssValueGrammar.TextIsValidFor("text-decoration", value))
                    ParseTextDecorationShorthand(value, style);
                break;
            case "text-decoration-line":
                style.TextDecorationLine = ParseTextDecorationLine(value);
                style.TextDecoration = LegacyTextDecorationOf(style.TextDecorationLine);
                break;
            case "text-decoration-style": style.TextDecorationStyle = ParseTextDecorationStyle(value); break;
            case "text-decoration-color": ApplyTextDecorationColor(style, value); break;
            case "text-decoration-thickness": ApplyTextDecorationThickness(style, value); break;
            case "text-underline-offset": ApplyTextUnderlineOffset(style, value); break;
            case "text-underline-position": style.TextUnderlinePosition = ParseTextUnderlinePosition(value); break;
            case "text-decoration-skip-ink":
                // The three keywords of the set, and nothing else (measured: 'space', 'leading' and
                // 'trailing' are refused, so they never reach the field at all).
                style.TextDecorationSkipInk = value.Trim().ToLowerInvariant() switch
                {
                    "none" => Acrux.Core.Dom.TextDecorationSkipInkType.None,
                    "all" => Acrux.Core.Dom.TextDecorationSkipInkType.All,
                    _ => Acrux.Core.Dom.TextDecorationSkipInkType.Auto,
                };
                break;
            // The mark and its colour are stored in the one spelling the echo, the expansion and the
            // computed surface print, so a page that wrote 'dot filled' and a page that wrote
            // 'filled dot' leave the engine saying the same thing (CSS Text-Emphasis 1 §3.2).
            case "text-emphasis":
                if (ShorthandExpander.ParseTextEmphasisParts(value) is { } emphasis)
                {
                    style.TextEmphasis = value;
                    style.TextEmphasisStyle = emphasis.Style;
                    if (emphasis.Color != null) style.TextEmphasisColor = emphasis.Color;
                }
                break;
            case "text-emphasis-color": style.TextEmphasisColor = value; break;
            case "text-emphasis-style":
                style.TextEmphasisStyle = ShorthandExpander.ParseEmphasisStyle(value) ?? value;
                break;
            case "text-emphasis-position":
                // Vertical side first, whichever way the page wrote the pair; the computed surface
                // drops a horizontal 'right' from this same text (see the serializer).
                style.TextEmphasisPosition =
                    CssValueGrammar.CanonicalTextEmphasisPosition(value) ?? "over";
                break;
            case "text-shadow": style.TextShadow = ParseTextShadow(value); break;
            case "text-overflow": ParseTextOverflow(value, style); break;
            case "text-wrap":
                // 'text-wrap' is the shorthand of text-wrap-mode + text-wrap-style
                // (CSS Text 4 §4). Tokens are classified rather than positional, and the
                // legacy string is kept in sync for the balancing code.
                {
                    string tw = value.Trim().ToLowerInvariant();
                    style.TextWrapMode = tw.Contains("nowrap") ? TextWrapModeType.NoWrap : TextWrapModeType.Wrap;
                    style.TextWrapStyle = tw.Contains("balance") ? TextWrapStyleType.Balanced
                        : tw.Contains("pretty") ? TextWrapStyleType.Pretty
                        : tw.Contains("stable") ? TextWrapStyleType.Stable : TextWrapStyleType.Auto;
                    RecomputeEffectiveWhiteSpace(style);
                }
                break;
            case "-webkit-line-clamp":
            case "line-clamp":
                // 'none' (or a non-positive integer) disables clamping; otherwise the
                // value is the maximum number of visible lines.
                style.LineClamp = int.TryParse(value.Trim(), out var clampLines) && clampLines > 0 ? clampLines : 0;
                break;
            case "vertical-align": ApplyVerticalAlign(style, value); break;
            case "white-space": ApplyWhiteSpaceShorthand(style, value); break;
            case "white-space-collapse":
                // CSS Text 4 §3.2 longhand of 'white-space'.
                style.WhiteSpaceCollapse = value.Trim().ToLowerInvariant() switch
                {
                    "preserve" => WhiteSpaceCollapseType.Preserve,
                    "break-spaces" => WhiteSpaceCollapseType.BreakSpaces,
                    "preserve-breaks" => WhiteSpaceCollapseType.PreserveBreaks,
                    "discard" => WhiteSpaceCollapseType.Discard,
                    _ => WhiteSpaceCollapseType.Collapse,
                };
                RecomputeEffectiveWhiteSpace(style);
                break;
            case "text-wrap-mode":
                // CSS Text 4 §4.1: the wrapping half of 'white-space'.
                style.TextWrapMode = value.Trim().ToLowerInvariant() == "nowrap"
                    ? TextWrapModeType.NoWrap : TextWrapModeType.Wrap;
                RecomputeEffectiveWhiteSpace(style);
                break;
            case "text-wrap-style":
                // CSS Text 4 §4.3. 'auto' is the initial; 'pretty' is browser-specific.
                style.TextWrapStyle = value.Trim().ToLowerInvariant() switch
                {
                    "stable" => TextWrapStyleType.Stable,
                    "balance" => TextWrapStyleType.Balanced,
                    "pretty" => TextWrapStyleType.Pretty,
                    _ => TextWrapStyleType.Auto,
                };
                RecomputeEffectiveWhiteSpace(style);
                break;
            case "word-break": style.WordBreak = ParseWordBreak(value); break;
            case "overflow-wrap": case "word-wrap": style.OverflowWrap = ParseOverflowWrap(value); break;
            case "visibility": style.Visibility = ParseVisibility(value); break;
            case "overflow":
                // Two-value shorthand: overflow: <x> <y>. The §3.3.1 pair constraints are NOT
                // applied here — StyleAdjuster.AdjustOverflow decides them on the computed
                // style, so that a longhand-written pair gets the same answer.
                {
                    var oparts = value.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    OverflowType oxs, oys;
                    if (oparts.Length >= 2) { oxs = ParseOverflow(oparts[0]); oys = ParseOverflow(oparts[1]); }
                    else { oxs = oys = ParseOverflow(value); }
                    style.OverflowX = oxs; style.OverflowY = oys;
                }
                break;
            case "overflow-x": style.OverflowX = ParseOverflow(value); break;
            // The logical overflow axes map straight onto the physical ones (CSS Logical
            // Properties 1): 'inline' is the horizontal axis in a horizontal writing mode
            // and 'block' the vertical, so 'overflow-inline: hidden' reads back on
            // 'overflow-x'. Without this arm the declaration is dropped and both read empty.
            case "overflow-inline": style.OverflowX = ParseOverflow(value); break;
            case "overflow-block": style.OverflowY = ParseOverflow(value); break;
            case "overflow-clip-margin":
                // CSS Overflow 3 §4.1: 'content-box' | 'border-box' | 'padding-box' | <length>.
                // A negative length is out of range and drops the declaration.
                {
                    // The box and the length may come in either order (CSS Overflow 3 §4.1), so the
                    // two words are told apart rather than matched as a phrase — measured:
                    // '10px content-box' and 'content-box 10px' both stand and both print
                    // 'content-box 10px'.
                    string cm = value.Trim().ToLowerInvariant();
                    var words = cm.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    if (words.Length is 0 or > 2) break;
                    string lengthText = "0px";
                    foreach (var word in words)
                    {
                        if (word == "content-box") style.OverflowClipMarginBox = OverflowClipMarginBox.ContentBox;
                        else if (word == "border-box") style.OverflowClipMarginBox = OverflowClipMarginBox.BorderBox;
                        else if (word == "padding-box") style.OverflowClipMarginBox = OverflowClipMarginBox.PaddingBox;
                        else lengthText = word;
                    }
                    if (lengthText != "0px")
                    {
                        var len = Length.Parse(lengthText);
                        // A negative length is out of range: drop the declaration.
                        if (len is PixelLength neg && neg.Value < 0) break;
                        style.OverflowClipMargin = len;
                    }
                }
                break;
            case "overflow-y": style.OverflowY = ParseOverflow(value); break;
            case "overflow-anchor": style.OverflowAnchor = value.ToLowerInvariant() == "none" ? OverflowAnchorType.None : OverflowAnchorType.Auto; break;
            case "overscroll-behavior": ApplyOverscrollBehavior(style, value); break;
            case "overscroll-behavior-x": style.OverscrollBehaviorX = ParseOverscrollBehavior(value); break;
            // Logical axes (CSS Overscroll Behavior 1 §3): for the horizontal writing
            // modes the engine supports, block maps to the y axis and inline to x.
            case "overscroll-behavior-block": style.OverscrollBehaviorY = ParseOverscrollBehavior(value); break;
            case "overscroll-behavior-inline": style.OverscrollBehaviorX = ParseOverscrollBehavior(value); break;
            // Legacy grid aliases (CSS Grid 1 §2.1.1, renamed by Grid 2): 'grid-gap'
            // takes <row-gap> <column-gap>, the same order as today's 'gap'.
            case "grid-gap": ParseGap(value, style); break;
            case "grid-row-gap": SetGap(style, value, row: true); break;
            case "grid-column-gap": SetGap(style, value, row: false); break;
            case "overscroll-behavior-y": style.OverscrollBehaviorY = ParseOverscrollBehavior(value); break;
            case "z-index": if (value != "auto") style.ZIndex = int.TryParse(value, out var z) ? z : null; break;
            case "border": ParseBorderShorthand(value, style); break;
            case "border-top": ParseBorderSide(style, "top", value); break;
            case "border-bottom": ParseBorderSide(style, "bottom", value); break;
            case "border-left": ParseBorderSide(style, "left", value); break;
            case "border-right": ParseBorderSide(style, "right", value); break;
            case "border-block-start": ParseBorderSide(style, "top", value); break;
            case "border-block-end": ParseBorderSide(style, "bottom", value); break;
            // The inline sides resolve against 'direction' (CSS Logical Properties 1 §2),
            // with a second mapping pass in StyleAdjuster.
            case "border-inline-start": ParseBorderSide(style, InlineStartSide(style), value); break;
            case "border-inline-end": ParseBorderSide(style, InlineEndSide(style), value); break;
            case "border-inline": ParseBorderSide(style, InlineStartSide(style), value); ParseBorderSide(style, InlineEndSide(style), value); break;
            case "border-block": ParseBorderSide(style, "top", value); ParseBorderSide(style, "bottom", value); break;
            case "border-inline-start-width": SetBorderWidthSide(style, InlineStartSide(style), value); break;
            case "border-inline-end-width": SetBorderWidthSide(style, InlineEndSide(style), value); break;
            case "border-inline-start-style": SetBorderStyleSide(style, InlineStartSide(style), value); break;
            case "border-inline-end-style": SetBorderStyleSide(style, InlineEndSide(style), value); break;
            case "border-inline-start-color": SetBorderColorSide(style, InlineStartSide(style), value); break;
            case "border-inline-end-color": SetBorderColorSide(style, InlineEndSide(style), value); break;
            case "border-inline-width": SetBorderPairSides(style, SetBorderWidthSide,
                InlineStartSide(style), InlineEndSide(style), value); break;
            case "border-inline-style": SetBorderPairSides(style, SetBorderStyleSide,
                InlineStartSide(style), InlineEndSide(style), value); break;
            case "border-inline-color": SetBorderPairSides(style, SetBorderColorSide,
                InlineStartSide(style), InlineEndSide(style), value); break;
            case "border-block-start-width": SetBorderWidthSide(style, "top", value); break;
            case "border-block-end-width": SetBorderWidthSide(style, "bottom", value); break;
            case "border-block-start-style": SetBorderStyleSide(style, "top", value); break;
            case "border-block-end-style": SetBorderStyleSide(style, "bottom", value); break;
            case "border-block-start-color": SetBorderColorSide(style, "top", value); break;
            case "border-block-end-color": SetBorderColorSide(style, "bottom", value); break;
            case "border-block-width": SetBorderPairSides(style, SetBorderWidthSide, "top", "bottom", value); break;
            case "border-block-style": SetBorderPairSides(style, SetBorderStyleSide, "top", "bottom", value); break;
            case "border-block-color": SetBorderPairSides(style, SetBorderColorSide, "top", "bottom", value); break;
            case "border-width": ParseBorderWidth(value, style); break;
            case "border-color": ParseBorderColor(value, style); break;
            case "border-style": ParseBorderStyle(value, style); break;
            case "border-top-width": style.BorderTopWidth = BorderWidthPx(value); style.AuthoredWidthSlots |= (uint)CurrentColorSlot.BorderTop; break;
            case "border-right-width": style.BorderRightWidth = BorderWidthPx(value); style.AuthoredWidthSlots |= (uint)CurrentColorSlot.BorderRight; break;
            case "border-bottom-width": style.BorderBottomWidth = BorderWidthPx(value); style.AuthoredWidthSlots |= (uint)CurrentColorSlot.BorderBottom; break;
            case "border-left-width": style.BorderLeftWidth = BorderWidthPx(value); style.AuthoredWidthSlots |= (uint)CurrentColorSlot.BorderLeft; break;
            case "border-top-style": style.BorderTopStyle = ParseBorderStyleValue(value); break;
            case "border-right-style": style.BorderRightStyle = ParseBorderStyleValue(value); break;
            case "border-bottom-style": style.BorderBottomStyle = ParseBorderStyleValue(value); break;
            case "border-left-style": style.BorderLeftStyle = ParseBorderStyleValue(value); break;
            case "border-top-color": style.BorderTopColor = ColorParser.Parse(value, style); MarkCurrentColor(style, CurrentColorSlot.BorderTop, value); break;
            case "border-right-color": style.BorderRightColor = ColorParser.Parse(value, style); MarkCurrentColor(style, CurrentColorSlot.BorderRight, value); break;
            case "border-bottom-color": style.BorderBottomColor = ColorParser.Parse(value, style); MarkCurrentColor(style, CurrentColorSlot.BorderBottom, value); break;
            case "border-left-color": style.BorderLeftColor = ColorParser.Parse(value, style); MarkCurrentColor(style, CurrentColorSlot.BorderLeft, value); break;
            case "border-radius": ParseBorderRadius(value, style); break;
            case "border-top-left-radius": ApplyRadiusPair(style, value, 0); break;
            // The corner-shape family (CSS Borders 4 §5): one to four shapes. The echo table has
            // already validated the word, so these only map it to the paint-time enum.
            case "corner-shape": ApplyCornerShapeShorthand(value, style); break;
            case "corner-top-left-shape": style.CornerTopLeftShape = ParseCornerShape(value); break;
            case "corner-top-right-shape": style.CornerTopRightShape = ParseCornerShape(value); break;
            case "corner-bottom-right-shape": style.CornerBottomRightShape = ParseCornerShape(value); break;
            case "corner-bottom-left-shape": style.CornerBottomLeftShape = ParseCornerShape(value); break;
            case "border-top-right-radius": ApplyRadiusPair(style, value, 1); break;
            case "border-bottom-right-radius": ApplyRadiusPair(style, value, 2); break;
            case "border-bottom-left-radius": ApplyRadiusPair(style, value, 3); break;
            // Logical corner radii (CSS Backgrounds 3 §5.3): 'start'/'end' name the
            // inline edges, so with 'direction: rtl' start-start is the TOP-RIGHT
            // corner. Queued with the other logical box properties so the mapping runs
            // once 'direction' is final (a 'direction' authored later still flips it).
            case "border-start-start-radius": ApplyRadiusPair(style, value, LogicalCorner(style, 0, 1)); break;
            case "border-start-end-radius": ApplyRadiusPair(style, value, LogicalCorner(style, 1, 0)); break;
            case "border-end-start-radius": ApplyRadiusPair(style, value, LogicalCorner(style, 3, 2)); break;
            case "border-end-end-radius": ApplyRadiusPair(style, value, LogicalCorner(style, 2, 3)); break;
            case "border-collapse": style.BorderCollapse = value.ToLowerInvariant() == "collapse"; break;
            case "border-spacing": ApplyBorderSpacing(style, value); break;
            // The two legacy spellings CSS Tables 1 §4.11 gives the shorthand's halves, and the pair
            // 'border-spacing' expands to — so a declaration that arrives as either of them has to
            // reach the same two fields the shorthand writes (measured: a sheet rule
            // 'border-spacing: 4px 6px' gaps the cells by 4px and 6px, and a page that writes
            // '-webkit-border-vertical-spacing: 9px' sets the row gap alone).
            case "-webkit-border-horizontal-spacing": ApplyBorderAxis(style, value, row: false); break;
            case "-webkit-border-vertical-spacing": ApplyBorderAxis(style, value, row: true); break;
            case "border-image": ParseBorderImageShorthand(value, style); break;
            case "border-image-source":
                style.BorderImageSource = NormalizeImageSource(value);
                style.BorderImageSourceText = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
                break;
            // Each part is stored in the one spelling the echo and the computed surface print
            // (CSS Backgrounds 3 §5); the grammar has already refused anything else.
            case "border-image-slice":
                style.BorderImageSlice = CssValueGrammar.CanonicalBorderImageSlice(value) ?? "100%";
                break;
            case "border-image-width":
                style.BorderImageWidth = CssValueGrammar.CanonicalBorderImageWidth(value) ?? "1";
                break;
            case "border-image-repeat":
                style.BorderImageRepeat = CssValueGrammar.CanonicalBorderImageRepeat(value) ?? "stretch";
                break;
            case "border-image-outset":
                style.BorderImageOutset = CssValueGrammar.CanonicalBorderImageOutset(value) ?? "0";
                break;
            case "box-sizing": style.BoxSizing = value.Contains("border") ? BoxSizingType.BorderBox : BoxSizingType.ContentBox; style.BoxSizingIsAuthored = true; break;
            case "opacity":
                // A percentage is the same number written the other way: 'opacity: 50%' is '0.5'
                // (measured — and the specified value prints the folded number too, which the echo
                // canonicaliser does). Out of range is clamped here, not refused.
                if (float.TryParse(value, out var o)) style.Opacity = Math.Clamp(o, 0, 1);
                else if (Acrux.Core.Dom.Animations.CssValueTokenizer.TrySplitUnit(
                             value.Trim(), out var op, out var opUnit) && opUnit == "%")
                    style.Opacity = (float)Math.Clamp(op / 100f, 0, 1);
                break;
            case "baseline-source":
                // CSS Inline 3 §3.1: one of three keywords, 'auto' the initial. The grammar has
                // already refused anything else, so an unknown word leaves the value alone.
                switch (value.Trim().ToLowerInvariant())
                {
                    case "auto": case "first": case "last":
                        style.BaselineSource = value.Trim().ToLowerInvariant();
                        break;
                }
                break;
            case "box-shadow": style.BoxShadow = ParseBoxShadow(value); break;
            case "flex-direction": style.FlexDirection = ParseFlexDirection(value); break;
            case "flex-wrap": style.FlexWrap = ParseFlexWrap(value); break;
            case "flex-grow": if (float.TryParse(value, out var g)) style.FlexGrow = g; break;
            case "flex-shrink": if (float.TryParse(value, out var s)) style.FlexShrink = s; break;
            case "flex-basis": style.FlexBasis = ParseFlexBasis(value); break;
            case "flex": ParseFlexShorthand(value, style); break;
            case "flex-flow": style.FlexFlow = value; ParseFlexFlow(value, style); break;
            case "order": if (int.TryParse(value, out var ord)) style.Order = ord; break;
            case "justify-content":
                {
                    var jc = CanonicalAlignmentValue(value, JustifyContentWords);
                    if (jc == null) break;
                    style.JustifyContent = ParseJustifyContent(jc);
                    style.JustifyContentCssText = jc;
                }
                break;
            case "justify-items":
                {
                    var ji = CanonicalAlignmentValue(value, JustifyItemsWords);
                    if (ji != null) style.JustifyItems = ji;
                }
                break;
            case "justify-self":
                {
                    var js = CanonicalAlignmentValue(value, JustifySelfWords);
                    if (js != null) style.JustifySelf = js;
                }
                break;
            case "align-items":
                {
                    var ai = CanonicalAlignmentValue(value, AlignItemsWords);
                    if (ai == null) break;
                    style.AlignItems = ParseAlignItems(ai);
                    style.AlignItemsCssText = ai;
                }
                break;
            case "align-self":
                {
                    var asf = CanonicalAlignmentValue(value, AlignSelfWords);
                    if (asf == null) break;
                    style.AlignSelf = ParseAlignSelf(asf);
                    style.AlignSelfCssText = asf;
                }
                break;
            case "align-content":
                {
                    var ac = CanonicalAlignmentValue(value, AlignContentWords);
                    if (ac != null) style.AlignContent = ac;
                }
                break;
            case "place-content":
                {
                    var (block, inline) = PlacePair(value, AlignContentWords, JustifyContentWords);
                    style.PlaceContent = PlacePairText(block, inline);
                    ApplyPlace(v => { style.AlignContent = v; },
                        v => { style.JustifyContent = ParseJustifyContent(v); style.JustifyContentCssText = v; },
                        block, inline);
                }
                break;
            case "place-items":
                {
                    var (block, inline) = PlacePair(value, AlignItemsWords, JustifyItemsWords);
                    style.PlaceItems = PlacePairText(block, inline);
                    ApplyPlace(v => { style.AlignItems = ParseAlignItems(v); style.AlignItemsCssText = v; },
                        v => style.JustifyItems = v, block, inline);
                }
                break;
            case "place-self":
                {
                    var (block, inline) = PlacePair(value, AlignSelfWords, JustifySelfWords);
                    style.PlaceSelf = PlacePairText(block, inline);
                    // The spelling travels with the enum, exactly as the 'align-self' longhand's own
                    // case writes it, or a 'place-self: unsafe center' would compute the keyword the
                    // page never wrote (measured: both sides read 'unsafe center').
                    ApplyPlace(v => { style.AlignSelf = ParseAlignSelf(v); style.AlignSelfCssText = v; },
                        v => style.JustifySelf = v, block, inline);
                }
                break;
            case "gap": ParseGap(value, style); break;
            case "row-gap": SetGap(style, value, row: true); break;
            case "column-gap": SetGap(style, value, row: false); break;
            case "column-count": style.ColumnCount = ParseColumnCount(value); break;
            case "column-fill": { var cf = value.Trim().ToLowerInvariant(); if (cf == "auto" || cf == "balance") style.ColumnFill = cf; break; }
            case "column-span":
                style.ColumnSpanAll = value.Trim().Equals("all", StringComparison.OrdinalIgnoreCase);
                break;
            // CSS Multi-Column 1 §3.5: 'columns' is the shorthand of column-width
            // and column-count; either component may be omitted ('auto' resets it).
            case "columns": ParseColumns(style, value); break;
            case "column-width": if (Length.TryParse(value, out var cw)) style.ColumnWidth = cw; break;

            // A5: column-rule 鈥?the multicol separator line.
            case "column-rule": ParseColumnRule(value, style); break;
            case "column-rule-width":
                if (value.Trim() is "thin") style.ColumnRuleWidth = 1f;
                else if (value.Trim() is "medium" or "auto") style.ColumnRuleWidth = 3f;
                else if (value.Trim() is "thick") style.ColumnRuleWidth = 5f;
                else style.ColumnRuleWidth = ParseSize(value) ?? 3f;
                break;
            case "column-rule-style": style.ColumnRuleStyle = ParseBorderStyleValue(value); break;
            case "column-rule-color": style.ColumnRuleColor = ColorParser.Parse(value, style); MarkCurrentColor(style, CurrentColorSlot.ColumnRule, value); break;
            // CSS Grid 1 §7.2.1: 'grid' is the template, the flow and the two implicit lists at
            // once, so the shorthand writes all six longhands — the two axes and the areas out of
            // the template it carries, the rest at their initial, which is what a page that says
            // 'grid: 1px / 2px' asked for (measured: that computes
            // '1px / 2px / none / row / auto / auto', six parts the computed value always says).
            case "grid":
                style.Grid = value;
                ParseGridTemplateShorthand(value, style);
                style.GridAutoFlow = GridAutoFlowType.Row;
                style.GridAutoRows = "auto";
                style.GridAutoColumns = "auto";
                break;
            case "grid-template": ParseGridTemplateShorthand(value, style); break;
            case "grid-template-columns": style.GridTemplateColumns = value == "none" ? null : value; break;
            case "grid-template-rows": style.GridTemplateRows = value == "none" ? null : value; break;
            case "grid-template-areas": style.GridTemplateAreas = CanonicalGridTemplateAreas(value); break;
            case "grid-auto-columns": style.GridAutoColumns = value; break;
            case "grid-auto-rows": style.GridAutoRows = value; break;
            case "grid-auto-flow": style.GridAutoFlow = ParseGridAutoFlow(value); break;
            case "grid-column":
                style.GridColumn = value;
                if (value.Contains('/')) { var parts = value.Split('/'); style.GridColumnStart = parts[0].Trim(); style.GridColumnEnd = parts.Length > 1 ? parts[1].Trim() : null; }
                else { style.GridColumnStart = value.Trim(); style.GridColumnEnd = null; }
                break;
            case "grid-column-start": style.GridColumnStart = value; break;
            case "grid-column-end": style.GridColumnEnd = value; break;
            case "grid-row":
                style.GridRow = value;
                if (value.Contains('/')) { var parts = value.Split('/'); style.GridRowStart = parts[0].Trim(); style.GridRowEnd = parts.Length > 1 ? parts[1].Trim() : null; }
                else { style.GridRowStart = value.Trim(); style.GridRowEnd = null; }
                break;
            case "grid-row-start": style.GridRowStart = value; break;
            case "grid-row-end": style.GridRowEnd = value; break;
            case "grid-area": style.GridArea = value; break;
            case "top": style.Top = Length.Parse(value); break;
            case "bottom": style.Bottom = Length.Parse(value); break;
            case "left": style.Left = Length.Parse(value); break;
            case "right": style.Right = Length.Parse(value); break;
            case "inset": ParseInsetShorthand(value, style); break;
            case "inset-block": ParseShorthand2(value, out var ibt, out var ibb); style.Top = ibt; style.Bottom = ibb; break;
            case "inset-inline": ParseShorthand2(value, out var iis, out var iie); ApplyInlineInset(style, iis, iie); break;
            case "inset-block-start": style.Top = Length.Parse(value); break;
            case "inset-block-end": style.Bottom = Length.Parse(value); break;
            case "inset-inline-start": ApplyInlineInset(style, Length.Parse(value), null); break;
            case "inset-inline-end": ApplyInlineInset(style, null, Length.Parse(value)); break;
            case "list-style-type": style.ListStyleType = ParseListStyleType(value, style); break;
            case "list-style-position": style.ListStylePosition = value.Contains("inside") ? ListStylePosition.Inside : ListStylePosition.Outside; break;
            // An image is more than an address: a gradient is a marker too, and the computed value
            // says the whole function back with its colours resolved
            // (measured: 'list-style-image: linear-gradient(red, blue)' computes the gradient where
            // the address-only reader answered 'none').
            case "list-style-image": style.ListStyleImage = NormalizeImageSource(value) ?? "none";
                break;
            case "list-style": ParseListStyle(value, style); break;
            case "cursor": style.Cursor = value; break;
            case "transform": style.Transform = value; break;
            // Both origins are canonicalised to the two- (or three-)token form the reference
            // engine reports: each keyword is filed on its own axis as the percentage it stands
            // for, lengths become pixels, an unnamed axis keeps '50%', and a zero depth is
            // dropped. A percentage stays a percentage here — the box it resolves against
            // belongs to layout, which is what the CSSOM reports as the used value.
            case "transform-origin":
                if (IndividualTransforms.CanonicalOrigin(value, style, allowDepth: true) is { } originText)
                    style.TransformOrigin = originText;
                break;
            case "perspective-origin":
                if (IndividualTransforms.CanonicalOrigin(value, style, allowDepth: false) is { } perspectiveOriginText)
                    style.PerspectiveOrigin = perspectiveOriginText;
                break;
            // Individual transform properties (CSS Transforms 2 §4). Canonicalised once, here,
            // so that the paint path and the CSSOM read the same text rather than each re-reading
            // what the page typed; and a declaration the grammar rejects stores nothing, which is
            // how the reference engine treats it — it resets nothing.
            case "translate":
                if (IndividualTransforms.CanonicalTranslate(value, style) is { } translateText)
                    style.Translate = translateText;
                break;
            case "rotate":
                if (IndividualTransforms.CanonicalRotate(value) is { } rotateText)
                    style.Rotate = rotateText;
                break;
            case "scale":
                if (IndividualTransforms.CanonicalScale(value) is { } scaleText)
                    style.Scale = scaleText;
                break;
            case "perspective":
                if (IndividualTransforms.CanonicalPerspective(value, style) is { } perspectiveText)
                    style.Perspective = perspectiveText;
                break;
            case "backface-visibility":
                if (IndividualTransforms.TryBackfaceVisibility(value, out var backfaceKeyword))
                    style.BackfaceVisibility = backfaceKeyword;
                break;
            case "transform-style":
                if (IndividualTransforms.TryTransformStyle(value, out var styleKeyword))
                    style.TransformStyle = styleKeyword;
                break;
            case "transform-box":
                if (IndividualTransforms.TryTransformBox(value, out var boxKeyword))
                    style.TransformBox = boxKeyword;
                break;
            // A shorthand that carries a var() cannot be split into longhands while the sheet is
            // parsed, so the cascade passes it through unresolved (StyleResolver.ExpandShorthands)
            // and the substitution arrives here. Storing the text on the shorthand's own field alone
            // would leave every longhand at its default: the substituted value has to be expanded
            // into the longhands it stands for, through the appliers a longhand declaration goes
            // through (measured: '--t: 2s; transition: var(--t) ease' computes a duration of 2s,
            // because CSS Variables 1 §2 substitutes before anything is computed).
            case "transition":
                style.Transition = value;
                ApplyExpandedShorthand("transition", value, style);
                break;
            case "transition-delay": style.TransitionDelay = value; break;
            case "transition-duration": style.TransitionDuration = value; break;
            case "transition-property": style.TransitionProperty = value; break;
            case "transition-timing-function":
                style.TransitionTimingFunction = CanonicalTimingFunction(value); break;
            case "animation":
                style.Animation = value;
                ApplyExpandedShorthand("animation", value, style);
                break;
            case "animation-name": style.AnimationName = value; break;
            case "animation-duration": style.AnimationDuration = value; break;
            case "animation-timing-function":
                style.AnimationTimingFunction = CanonicalTimingFunction(value); break;
            case "animation-delay": style.AnimationDelay = value; break;
            case "animation-iteration-count": style.AnimationIterationCount = value; break;
            case "animation-direction": style.AnimationDirection = value; break;
            case "animation-fill-mode": style.AnimationFillMode = value; break;
            case "animation-play-state": style.AnimationPlayState = value; break;
            case "pointer-events":
                // CSS UI 4 §11. The whole keyword family is valid on any element (the SVG-only
                // members just behave like 'auto' outside SVG), and anything else is an invalid
                // declaration: the reference engine leaves the property at its initial 'auto'
                // rather than storing the typo.
                if (IsPointerEventsKeyword(value)) style.PointerEvents = value.Trim().ToLowerInvariant();
                break;
            case "user-select": style.UserSelect = value; break;
            case "text-indent":
                {
                    // [ each-line || hanging ] <length>  (CSS Text 3 §5.2)
                    var indentTokens = ShorthandExpander.SplitShorthand(value);
                    style.TextIndentHanging = false;
                    style.TextIndentEachLine = false;
                    var rest = new List<string>();
                    foreach (var token in indentTokens)
                    {
                        if (token.Equals("hanging", StringComparison.OrdinalIgnoreCase))
                            style.TextIndentHanging = true;
                        else if (token.Equals("each-line", StringComparison.OrdinalIgnoreCase))
                            style.TextIndentEachLine = true;
                        else
                            rest.Add(token);
                    }
                    if (Length.TryParse(string.Join(" ", rest), out var ti))
                    {
                        style.TextIndentMath = null;
                        if (ti is PercentLength tip)
                        {
                            style.TextIndent = 0;
                            style.TextIndentPercent = tip.Value;
                        }
                        else if (ti is MathLength mathLen)
                        {
                            // A calc() with a percentage must resolve against the
                            // containing block inline size, which is unknown here;
                            // defer the whole expression to line-break time.
                            style.TextIndent = 0;
                            style.TextIndentPercent = 0;
                            style.TextIndentMath = string.Join(" ", rest);
                        }
                        else
                        {
                            // em/ex/ch/lh resolve against this element's own font, which is only
                            // known once the font properties have been applied.
                            style.TextIndent = ti.ToPixels(style.FontSize, style.RootFontSizeOrInitial, 0, 0);
                            style.TextIndentPercent = 0;
                        }
                    }
                }
                break;
            case "letter-spacing":
                // 'normal' is a value of its own, not a zero length: the two shape the text the
                // same but read back differently (CSS Text 4 §5.1).
                if (value.Equals("normal", StringComparison.OrdinalIgnoreCase))
                {
                    style.LetterSpacing = 0;
                    style.LetterSpacingIsNormal = true;
                }
                else if (Length.TryParse(value, out var ls))
                {
                    style.LetterSpacing = ls.ToPixels(style.FontSize, style.RootFontSizeOrInitial, 0, 0);
                    style.LetterSpacingIsNormal = false;
                    style.LetterSpacingPercent = PercentOf(value);
                }
                break;
            case "word-spacing":
                if (value.Equals("normal", StringComparison.OrdinalIgnoreCase))
                {
                    style.WordSpacing = 0;
                    style.WordSpacingIsNormal = true;
                }
                else if (Length.TryParse(value, out var ws))
                {
                    style.WordSpacing = ws.ToPixels(style.FontSize, style.RootFontSizeOrInitial, 0, 0);
                    style.WordSpacingIsNormal = false;
                    style.WordSpacingPercent = PercentOf(value);
                }
                break;
            case "direction": style.Direction = value.ToLowerInvariant() == "rtl" ? "rtl" : "ltr"; break;
            case "unicode-bidi": style.UnicodeBidi = value.ToLowerInvariant(); break;
            case "writing-mode": style.WritingMode = ParseWritingMode(value); break;
            case "text-orientation": break; // recognized but minimal handling
            case "text-transform": style.TextTransform = value.ToLowerInvariant(); break;
            case "text-rendering": style.TextRendering = value.ToLowerInvariant(); break;
            case "font":
                ParseFontShorthand(value, style);
                break;
            case "font-family": style.FontFamily = ParseFontFamily(value); break;
            case "font-size": break; // handled in high-priority
            case "font-weight": break; // handled in high-priority
            case "font-style": break; // handled in high-priority
            case "line-height": break; // handled in high-priority
            case "font-variant":
                style.FontVariant = value.ToLowerInvariant();
                // Normalize the caps keyword onto the same cascade slot as
                // font-variant-caps (CSS Fonts 4 §3.5): 'font-variant: x' is
                // 'font-variant-caps: x' plus resetting the other variant
                // longhands, so a later 'font-variant-caps: normal' must be
                // able to override it.
                {
                    var tokens = value.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    foreach (var token in tokens)
                        if (token is "small-caps" or "all-small-caps" or "petite-caps" or "all-petite-caps" or "unicase" or "titling-caps")
                        {
                            style.FontVariantCaps = token;
                            break;
                        }
                    if (Array.Exists(tokens, static t => t == "normal"))
                        style.FontVariantCaps = "normal";
                }
                break;
            case "font-variant-caps": style.FontVariantCaps = value.ToLowerInvariant(); break;
            case "font-stretch": style.FontStretch = value.ToLowerInvariant(); break;
            case "font-kerning": style.FontKerning = value.ToLowerInvariant(); break;
            case "font-synthesis":
                if (TryParseFontSynthesis(value, out var synthesis)) style.FontSynthesis = synthesis;
                break;
            case "font-synthesis-weight":
                if (TryParseFontSynthesisLonghand(value, out var fsWeight))
                    style.FontSynthesis = SetFlag(style.FontSynthesis, FontSynthesisType.Weight, fsWeight);
                break;
            case "font-synthesis-style":
                if (TryParseFontSynthesisLonghand(value, out var fsStyle))
                    style.FontSynthesis = SetFlag(style.FontSynthesis, FontSynthesisType.Style, fsStyle);
                break;
            case "font-synthesis-small-caps":
                if (TryParseFontSynthesisLonghand(value, out var fsCaps))
                    style.FontSynthesis = SetFlag(style.FontSynthesis, FontSynthesisType.SmallCaps, fsCaps);
                break;
            case "font-optical-sizing": style.FontOpticalSizing = value.ToLowerInvariant(); break;
            case "font-variation-settings": style.FontVariationSettings = value; break;
            case "font-feature-settings": style.FontFeatureSettings = value; break;
            case "font-size-adjust":
                // 'none' says so in words and a ratio says so in a number; the grammar has already
                // refused a percentage and a negative, and 'from-font' leaves the property at 'none'
                // because there is no font-aspect table to read the value out of yet (#278). The
                // metric the ratio is measured from travels beside it, and 'ex-height' — the metric
                // a bare number already means — keeps no word of its own (measured).
                var fas = CanonicalFontSizeAdjust(value);
                style.FontSizeAdjustTag = fas.Text == null ? null : fas.Tag;
                style.FontSizeAdjust = fas.Text == null ? null : fas.Ratio;
                break;
            case "outline": ParseOutlineShorthand(value, style); break;
            case "outline-width":
                style.OutlineWidth = BorderWidthPx(value);
                style.AuthoredWidthSlots |= (uint)CurrentColorSlot.Outline;
                break;
            case "outline-color": style.OutlineColor = ColorParser.Parse(value, style); MarkCurrentColor(style, CurrentColorSlot.Outline, value); break;
            case "outline-style":
                // 'auto' is an outline-only style (CSS UI 4 §3.3); the shared border parser has no
                // word for it, so it is recorded beside the enum rather than folded into 'none'.
                style.OutlineStyleIsAuto = value.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase);
                style.OutlineStyle = ParseBorderStyleValue(value);
                break;
            case "outline-offset": style.OutlineOffset = ParseSize(value) ?? 0; break;
            case "table-layout": style.TableLayout = value.ToLowerInvariant() == "fixed" ? "fixed" : "auto"; break;
            case "caption-side": style.CaptionSide = value.ToLowerInvariant() == "bottom" ? "bottom" : "top"; break;
            case "empty-cells": style.EmptyCells = value.ToLowerInvariant() == "hide" ? "hide" : "show"; break;
            case "content":
                // An attr() whose fallback is not a string leaves the property at its initial
                // value while the declaration itself stays in the sheet (CSS Values 5 §2.2.2).
                if (!ContentHasUnusableAttrFallback(value)) style.Content = value;
                break;
            case "counter-increment": style.CounterIncrement = value; break;
            // 'counter-reset' does not inherit, so 'inherit' resolves to the parent's
            // computed value — 'none' when the parent has none. Without this guard the
            // keyword falls through and echoes 'inherit 0' (measured).
            case "counter-reset":
                style.CounterReset = value.Trim().Equals("inherit", StringComparison.OrdinalIgnoreCase)
                    ? "none" : value;
                break;
            case "counter-set": style.CounterSet = value; break;
            case "quotes": style.Quotes = value; break;
            case "aspect-ratio":
                // The value is a ratio of two numbers, and both are kept: a box sized from
                // '1 / 2' and one sized from '0.5' lay out the same, but a script reading the
                // computed value gets the pair back, in the author's own numbers. An 'auto'
                // written beside the ratio is part of what the page said, so it stays in the text
                // the engine prints (measured: 'auto 1 / 2' reads back 'auto 1 / 2') while layout
                // still sees the ratio.
                {
                    var ratioText = value.Trim();
                    bool ratioAuto = ratioText.StartsWith("auto", StringComparison.OrdinalIgnoreCase);
                    if (ratioAuto) ratioText = ratioText[4..].Trim();
                    var sides = Acrux.Core.Css.CssValueText.SplitRatioSides(ratioText);
                    float? num = null, den = null;
                    if (sides.Count == 1 && TryRatioSide(sides[0], out var single))
                    { num = single; den = 1f; }
                    else if (sides.Count == 2 && TryRatioSide(sides[0], out var av)
                        && TryRatioSide(sides[1], out var bv)) { num = av; den = bv; }
                    // Both sides are [0,∞): 'aspect-ratio: 0' is the value '0 / 1' and '1 / 0' stands
                    // as written (measured), while the grammar has already refused a negative. A zero
                    // denominator prices nothing, so layout is given no ratio and the printed pair
                    // carries what the page said.
                    if (num is >= 0 && den is >= 0)
                    {
                        style.AspectRatio = den > 0 ? num.Value / den.Value : 0f;
                        var pair = $"{Acrux.Core.Dom.Animations.CssValueTokenizer.Num(num.Value)} / "
                            + $"{Acrux.Core.Dom.Animations.CssValueTokenizer.Num(den.Value)}";
                        style.AspectRatioPair = ratioAuto ? "auto " + pair : pair;
                    }
                    else if (ratioText.Length == 0)
                    {
                        style.AspectRatio = 0;
                        style.AspectRatioPair = null;
                    }
                }
                break;
            case "object-fit": style.ObjectFit = ParseObjectFit(value); break;
            case "object-position":
                // A <position> names its axes by KEYWORD, not by the order the page wrote them:
                // 'top' is the vertical axis and leaves the horizontal in the middle, so reading
                // parts[0] as x put 'top' on the wrong axis and 'object-position: top' computed
                // '0% 50%' where the reference engine says '50% 0%' (CSS Images 3 §5, measured).
                {
                    var scratch = new ComputedStyle();
                    ParseBackgroundPosition(value, scratch);
                    style.ObjectPositionX = scratch.BackgroundPositionX;
                    style.ObjectPositionY = scratch.BackgroundPositionY;
                }
                break;
            case "filter": style.Filter = value; break;
            case "backdrop-filter": style.BackdropFilter = value; break;
            case "clip-path": style.ClipPath = value; break;
            case "mask": style.Mask = value; break;
            case "mask-image": style.MaskImage = value; break;
            // Each of these is a comma list of layers ('<layer>#'), so one bad layer
            // invalidates the WHOLE declaration — and the list is kept per layer so a mask with
            // three images and two positions can cycle them independently.
            case "mask-clip":
                ApplyMaskLayers(style, value, allowNoClip: true,
                    (v, one) => { v.MaskClip = one; }, (v, list) => { v.MaskClipLayers = list; },
                    entry => IsMaskBoxList(entry, allowNoClip: true));
                break;
            case "mask-origin":
                ApplyMaskLayers(style, value, allowNoClip: false,
                    (v, one) => { v.MaskOrigin = one; }, (v, list) => { v.MaskOriginLayers = list; },
                    entry => IsMaskBoxList(entry, allowNoClip: false));
                break;
            case "mask-composite":
                ApplyMaskLayers(style, value, allowNoClip: false,
                    (v, one) => { v.MaskComposite = one; }, (v, list) => { v.MaskCompositeLayers = list; },
                    entry => IsKeywordList(entry, "add", "subtract", "intersect", "exclude"));
                break;
            case "mask-mode":
                ApplyMaskLayers(style, value, allowNoClip: false,
                    (v, one) => { v.MaskMode = one; }, (v, list) => { v.MaskModeLayers = list; },
                    entry => IsKeywordList(entry, "match-source", "alpha", "luminance"));
                break;
            case "mask-position":
                // Position entries are validated loosely (the grammar is the background one);
                // what matters here is that the list survives, and the serializer resolves the
                // keywords to the percentages the reference engine reports.
                ApplyMaskLayers(style, value, allowNoClip: false,
                    (v, one) => { v.MaskPosition = one; }, (v, list) => { v.MaskPositionLayers = list; },
                    entry => entry.Length > 0 && !entry.Contains(","));
                break;
            case "mask-repeat":
                ApplyMaskLayers(style, value, allowNoClip: false,
                    (v, one) => { v.MaskRepeat = one; }, (v, list) => { v.MaskRepeatLayers = list; },
                    entry => IsMaskRepeat(entry));
                break;
            case "mask-size":
                ApplyMaskLayers(style, value, allowNoClip: false,
                    (v, one) => { v.MaskSize = one; }, (v, list) => { v.MaskSizeLayers = list; },
                    entry => IsMaskSize(entry));
                break;
            case "isolation": style.Isolation = value.ToLowerInvariant() == "isolate" ? IsolationType.Isolate : IsolationType.Auto; break;
            case "mix-blend-mode": style.MixBlendMode = ParseMixBlendMode(value); break;
            case "image-rendering": style.ImageRendering = ParseImageRendering(value); break;
            case "contain": style.Contain = ParseContain(value); break;
            case "content-visibility": style.ContentVisibility = ParseContentVisibility(value); break;
            case "contain-intrinsic-size": ApplyContainIntrinsicSize(style, value); break;
            case "contain-intrinsic-width": ApplyContainIntrinsicAxis(style, "width", value); break;
            case "contain-intrinsic-height": ApplyContainIntrinsicAxis(style, "height", value); break;
            case "contain-intrinsic-inline-size": ApplyContainIntrinsicAxis(style, "inline", value); break;
            case "contain-intrinsic-block-size": ApplyContainIntrinsicAxis(style, "block", value); break;
            case "will-change": style.WillChange = value; break;
            case "scroll-behavior": style.ScrollBehavior = value.ToLowerInvariant() == "smooth" ? ScrollBehaviorType.Smooth : ScrollBehaviorType.Auto; break;
            case "tab-size": ParseTabSize(style, value); break;
            case "hyphenate-character":
                // CSS Text 4 §5.1: 'auto' or a <string>. 'none' is not a value here, so
                // an invalid declaration must leave the property untouched (measured: Edge
                // reports 'auto' for a rule that says 'none').
                {
                    string hc = value.Trim();
                    if (hc.Equals("auto", StringComparison.OrdinalIgnoreCase))
                        style.HyphenateCharacter = "auto";
                    else if (hc.Length >= 2 && (hc[0] == '"' || hc[0] == '\'')
                             && hc[^1] == hc[0])
                        style.HyphenateCharacter = UnescapeCssString(hc[1..^1]);
                }
                break;
            case "hyphens": style.Hyphens = ParseHyphens(value); break;
            case "ruby-position":
                // CSS Ruby 1 §4.3: the annotation sits over, under or between base and text;
                // 'left'/'right' are the vertical-writing-mode spellings. Any other keyword is
                // not a value here, so the declaration is dropped and the inherited position
                // stays.
                {
                    string rp = value.Trim().ToLowerInvariant();
                    if (rp is "over" or "under" or "inter-character" or "left" or "right")
                        style.RubyPosition = rp;
                }
                break;
            case "line-break":
                style.LineBreak = ParseLineBreak(value);
                style.LineBreakAuthored = value.Trim().ToLowerInvariant(); break;
            case "text-justify": style.TextJustify = ParseTextJustify(value); break;
            case "hanging-punctuation": style.HangingPunctuation = value.ToLowerInvariant(); break;
            // The keyword family the engine declares but does not act on. Each case canonicalises
            // the way the reference engine prints the value and answers null when the text is no
            // value at all, which leaves the property at its initial (measured per property; the
            // grammars themselves are gated in CssValueGrammar, so these only re-order and re-spell).
            case "touch-action": style.TouchAction = CanonicalTouchAction(value); break;
            case "paint-order": style.PaintOrder = CanonicalPaintOrder(value); break;
            case "vector-effect":
                style.VectorEffect = IsOneOfLower(value, "none", "non-scaling-stroke") ? value.ToLowerInvariant() : null;
                break;
            case "shape-rendering":
                style.ShapeRendering = IsOneOfLower(value, "auto", "optimizeSpeed", "crispEdges",
                    "geometricPrecision") ? value.ToLowerInvariant() : null;
                break;
            case "color-rendering":
                style.ColorRendering = IsOneOfLower(value, "auto", "optimizeSpeed", "optimizeQuality")
                    ? value.ToLowerInvariant() : null;
                break;
            case "color-interpolation":
            case "color-interpolation-filters":
                {
                    var canonical = IsOneOfLower(value, "auto", "sRGB", "linearRGB")
                        ? value.ToLowerInvariant() : null;
                    if (name == "color-interpolation-filters") style.ColorInterpolationFilters = canonical;
                    else style.ColorInterpolation = canonical;
                    break;
                }
            case "image-orientation":
                // 'from-image' is the initial and 'none' the only other spelling this engine (and,
                // measured, the reference engine on the boxes it draws) reports; an angle or 'flip'
                // reads back 'from-image' there, so the declaration is kept and prints the initial.
                style.ImageOrientation = IsOneOfLower(value, "none") ? "none"
                    : IsImageOrientationAngle(value) ? "from-image"
                    : IsOneOfLower(value, "from-image") ? "from-image" : null;
                break;
            case "text-security":
            case "-webkit-text-security":
                // Both spellings reach the applier — the cascade hands it the name the page wrote as
                // well as the canonical one — and the unprefixed 'text-security' can only arrive
                // from a sheet this engine wrote for itself, because a page's unprefixed declaration
                // is dropped where declarations are read (the reference engine has no such
                // property). The custom-character form is refused there too (measured).
                style.TextSecurity = IsOneOfLower(value, "none", "disc", "circle", "square")
                    ? value.ToLowerInvariant() : null;
                break;
            case "resize": style.Resize = ParseResize(value); break;
            case "field-sizing":
                // 'field-sizing: fixed | content'. The two words the draft spelled beside them
                // ('normal' and 'size') invalidate the declaration rather than resetting the axis,
                // so neither is folded into the fixed branch the property starts in
                // (measured: 'field-sizing: normal' and '… : size' each read back nothing).
                switch (value.Trim().ToLowerInvariant())
                {
                    case "fixed": style.FieldSizing = FieldSizingType.Fixed; break;
                    // The older draft's spelling of the same thing, still answered for the pages
                    // that wrote it before the keyword was renamed.
                    case "normal": style.FieldSizing = FieldSizingType.Normal; break;
                    case "content": style.FieldSizing = FieldSizingType.Content; break;
                }
                break;
            // CSS MathML Core §5.3: two inherited words, each from its own closed set. The
            // grammar has refused anything else by now, so the value is stored lower-cased and the
            // computed value says it back (measured: 'math-style: compact' computes 'compact' and
            // so does 'math-shift: compact'; the TeX words 'superscript' and 'subscript' are
            // refused by both engines).
            case "math-style":
            case "math-shift":
                if (IsOneOfLower(value, "normal", "compact"))
                {
                    if (name.Equals("math-style", StringComparison.OrdinalIgnoreCase))
                        style.MathStyle = value.Trim().ToLowerInvariant();
                    else style.MathShift = value.Trim().ToLowerInvariant();
                }
                break;
            // CSS 2.1 §11.1.2: the legacy 'clip' of an absolutely positioned box. The engine keeps
            // the text its own canonicaliser wrote — 'auto' or a rect() with four sides — because
            // that is exactly what a page reads back (measured), and the clipping rectangle itself
            // is the layout's to price when it draws the box.
            case "clip": style.Clip = value.Trim().ToLowerInvariant(); break;
            case "zoom": style.Zoom = ParseZoom(value); break;
            case "all": break; // all shorthand - handled via reset cascade
            // Read, validated, stored and echoed but not consumed: no layout drops a large initial
            // and no platform inflates a font size, so the value is kept for the surfaces a page
            // reads it back through (measured: both compute what was written).
            case "initial-letter":
                style.InitialLetter = CanonicalInitialLetterText(value) ?? "normal"; break;
            case "text-size-adjust":
            case "-webkit-text-size-adjust":
                style.TextSizeAdjust = value.Trim().ToLowerInvariant(); break;

            case "box-decoration-break":
                style.BoxDecorationBreak = value.Trim().StartsWith("clone", StringComparison.OrdinalIgnoreCase)
                    ? BoxDecorationBreakType.Clone : BoxDecorationBreakType.Slice;
                break;
            case "break-before":
                if (ParseBreakBetween(name, value) is { } brkB) style.BreakBefore = brkB;
                break;
            case "page-break-before":
                if (ParseBreakBetween(name, value) is { } brkPB) style.BreakBefore = brkPB;
                break;
            case "-webkit-column-break-before":
                if (ParseBreakBetween(name, value) is { } brkWPB) style.BreakBefore = brkWPB;
                break;
            case "break-after":
                if (ParseBreakBetween(name, value) is { } brkA) style.BreakAfter = brkA;
                break;
            case "page-break-after":
                if (ParseBreakBetween(name, value) is { } brkPA) style.BreakAfter = brkPA;
                break;
            case "-webkit-column-break-after":
                if (ParseBreakBetween(name, value) is { } brkWPA) style.BreakAfter = brkWPA;
                break;
            case "break-inside":
                if (ParseBreakInside(name, value) is { } brkI) style.BreakInside = brkI;
                break;
            case "page-break-inside":
                if (ParseBreakInside(name, value) is { } brkPI) style.BreakInside = brkPI;
                break;
            case "-webkit-column-break-inside":
                if (ParseBreakInside(name, value) is { } brkWPI) style.BreakInside = brkWPI;
                break;
            // Both were empty stubs: the declaration was accepted (so nothing warned)
            // and then thrown away, which also silently disabled the multicol
            // 'orphans' floor that ColumnLayoutAlgorithm reads from this style.
            // CSS Text 3 §5.5.1/GCP: <integer> with a minimum of 1; anything below is
            // out of range and the declaration is dropped, keeping the inherited value.
            case "orphans":
                if (TryFragmentationCount(value, out var orphans)) style.Orphans = orphans;
                break;
            case "widows":
                if (TryFragmentationCount(value, out var widows)) style.Widows = widows;
                break;
        }
    }
    catch (FormatException) { /* Gracefully skip malformed CSS values */ }
    catch (OverflowException) { /* Skip values that are too large/small */ }
    catch (Exception) { /* Catch any other parsing errors */ }
    }


    public static void ParseShorthand4(string value, out Length top, out Length right, out Length bottom, out Length left)
    {
        var parts = ShorthandExpander.SplitShorthand(value);
        top = Length.Parse(parts.Count > 0 ? parts[0] : "0");
        right = Length.Parse(parts.Count > 1 ? parts[1] : parts[0]);
        bottom = Length.Parse(parts.Count > 2 ? parts[2] : parts[0]);
        left = Length.Parse(parts.Count > 3 ? parts[3] : (parts.Count > 1 ? parts[1] : parts[0]));
    }

    /// <summary>
    /// A5: `column-rule: &lt;width&gt; || &lt;style&gt; || &lt;color&gt;` — the multicol
    /// separator line. Same token classification family as border shorthands.
    /// </summary>
    public static void ParseColumnRule(string value, ComputedStyle style)
    {
        foreach (var raw in ShorthandExpander.SplitShorthand(value))
        {
            var p = raw.Trim();
            if (string.IsNullOrEmpty(p)) continue;

            switch (p)
            {
                case "thin": style.ColumnRuleWidth = 1f; continue;
                case "medium" or "auto": style.ColumnRuleWidth = 3f; continue;
                case "thick": style.ColumnRuleWidth = 5f; continue;
            }

            if (p is "none" or "hidden" or "solid" or "dashed" or "dotted"
                or "double" or "groove" or "ridge" or "inset" or "outset")
            {
                style.ColumnRuleStyle = ParseBorderStyleValue(p);
                continue;
            }

            if (p.StartsWith('#') || p.StartsWith("rgb") || p.StartsWith("hsl")
                || ColorParser.IsColorName(p))
            {
                style.ColumnRuleColor = ColorParser.Parse(p, style);
                MarkCurrentColor(style, CurrentColorSlot.ColumnRule, p);
                continue;
            }

            if (float.TryParse(p.EndsWith("px", StringComparison.OrdinalIgnoreCase) ? p[..^2] : p,
                    out var wpx))
                style.ColumnRuleWidth = Math.Max(0, wpx);
        }
    }


    /// <summary>Record 'font-size' together with whether it is still the default.
    /// Every path that assigns a font size (the longhand, the 'font' shorthand, the
    /// typed cascade, pseudo-element styles) must go through here, because the
    /// generic 'monospace' substitutes its own size only while the value has never
    /// been authored — and 'medium' is the initial keyword, so it does not count as
    /// authored (measured in Edge, see ComputedStyle.FontSizeIsDefault).</summary>
    public static void SetFontSize(ComputedStyle style, string? specified, float size)
    {
        // The number a font size stops at: the reference engine reports and lays out
        // '10000px' for any size above it, because a larger glyph is outside what its font
        // machinery can measure (measured: 'font-size: 2147483647px' computes '10000px').
        style.FontSize = size > MaxFontSize ? MaxFontSize : size;
        string s = specified?.Trim().ToLowerInvariant() ?? "";
        style.FontSizeIsDefault = s.Length == 0 || s == "medium" || s == "auto";
    }

    /// <summary>The largest font size the engine carries, in CSS pixels.</summary>
    public const float MaxFontSize = 10000f;

    public static float ParseFontSize(string value, ComputedStyle? parentStyle,
        float rootFontSize = 16f, float viewportWidth = 0f, float viewportHeight = 0f)
    {
        float parentFontSize = parentStyle?.FontSize ?? 16;
        string v = value?.Trim() ?? "";
        // Font-relative units (cap/ex/ch/ic/lh and root variants) resolve against
        // the parent font's real metrics; viewport units (vw/vh/svh/lvh/dvh/…)
        // against the viewport; and a deferred math expression against the parent's
        // font size, which is the percentage base a 'font-size' has (CSS Fonts 4 §7.1).
        // Both go through the general Length path, which the string-slicing
        // ParseFontSize does not cover. The element's own font-size is not known yet,
        // so the unit context is the parent style.
        if ((IsMetricOrViewportLength(v) || IsMathFunction(v)) && parentStyle != null)
        {
            using var _scope = FontUnitContext.Use(parentStyle);
            var parsed = Length.Parse(v);
            // A 'font-size' percentage is a share of the PARENT font size (CSS Fonts 4 §7.1), and
            // that is the one box this property has to price it against: an expression that mixes
            // one with a length is otherwise left unsolved (measured: 'font-size: calc(2ch + 1%)'
            // on a 16px parent is 16.16px, not the 2ch alone).
            float px = parsed is MathLength math && math.Expression.Contains('%')
                ? math.ToPixelsAgainstPercentageBase(parentFontSize, rootFontSize, viewportWidth, viewportHeight)
                : parsed.ToPixels(parentFontSize, rootFontSize, viewportWidth, viewportHeight);
            if (!float.IsNaN(px) && px > 0)
                return px;
        }
        return Length.ParseFontSize(v, parentFontSize, rootFontSize, viewportWidth, viewportHeight);
    }

    /// <summary>One side of <c>aspect-ratio</c> read as a number: a plain number, or a math
    /// expression that resolves to a count. The reference engine computes
    /// 'aspect-ratio: calc(1 + 1)' as '2 / 1', so the number the expression stands for has to reach
    /// both layout and the computed surface, not just the echo the CSSOM prints (measured).</summary>
    private static bool TryRatioSide(string text, out float value)
    {
        value = 0;
        if (float.TryParse(text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var plain))
        {
            value = plain;
            return true;
        }
        if (text.IndexOf('(') < 0) return false;
        var resolved = CssFunctionEvaluator
            .Evaluate(text, null, 16f, 16f, 0, 0, forceMath: true).Trim();
        if (!float.TryParse(resolved, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var number)) return false;
        value = number;
        return true;
    }

    /// <summary>True for a value whose arithmetic has to be evaluated before the unit is
    /// known — 'calc()', 'min()', 'max()', 'clamp()'. The cascade folds most of these itself;
    /// one that still carries a percentage reaches here, where the parent font size is the base.</summary>
    private static bool IsMathFunction(string v)
        => v.StartsWith("calc(", StringComparison.OrdinalIgnoreCase)
        || v.StartsWith("min(", StringComparison.OrdinalIgnoreCase)
        || v.StartsWith("max(", StringComparison.OrdinalIgnoreCase)
        || v.StartsWith("clamp(", StringComparison.OrdinalIgnoreCase);

    private static bool IsMetricOrViewportLength(string v)
    {
        foreach (var u in new[]
                 {
                     "cap", "ex", "ch", "ic", "lh", "rcap", "rex", "rch", "ric", "rlh",
                     "svw", "svh", "lvw", "lvh", "dvw", "dvh", "vi", "vb", "vmin", "vmax", "vw", "vh",
                 })
            if (v.EndsWith(u, StringComparison.OrdinalIgnoreCase) && v.Length > u.Length
                && (char.IsDigit(v[0]) || v[0] == '.' || v[0] == '+' || v[0] == '-'))
                return true;
        return false;
    }

    /// <summary>'font-weight' onto the two fields the property has: the enum step the face
    /// selection chooses and the number the computed value says. A weight is any number from 1 to
    /// 1000, and the number the page wrote is the number the engine prints — '550' does not become
    /// '600' and '1.5' does not become '2' (both measured). The two relative keywords are resolved
    /// against the weight the element inherited, which is the number already in the style being
    /// built, and the table CSS Fonts 4 §4.2 gives is the one the reference engine answers from:
    /// 100-300 → lighter 100 / bolder 400, 400-600 → 100 / 700, 700 → 400 / 900, 800-900 →
    /// 700 / 900 (measured at every one of those parents).</summary>
    public static void ApplyFontWeight(ComputedStyle style, string value)
    {
        var v = value.Trim().ToLowerInvariant();
        // The parent's weight, not the element's own running value: a second relative declaration
        // on the same element reads the same parent (CSS Fonts 4 §4.2).
        float parent = style.InheritedFontWeightNumber ?? (style.FontWeightNumber > 0 ? style.FontWeightNumber : 400f);
        if (v.Equals("bolder", StringComparison.OrdinalIgnoreCase)
            || v.Equals("lighter", StringComparison.OrdinalIgnoreCase))
        {
            bool up = v.Length == 6;
            float number = ResolveRelativeWeight(parent, up);
            style.FontWeightNumber = number;
            style.FontWeight = NearestFontWeight(number);
            return;
        }
        if (v.Equals("normal", StringComparison.OrdinalIgnoreCase))
        {
            style.FontWeightNumber = 400f;
            style.FontWeight = FontWeight.Normal;
            return;
        }
        if (v.Equals("bold", StringComparison.OrdinalIgnoreCase))
        {
            style.FontWeightNumber = 700f;
            style.FontWeight = FontWeight.Bold;
            return;
        }
        if (TryWeightNumber(v, out var weight))
        {
            style.FontWeightNumber = weight;
            style.FontWeight = NearestFontWeight(weight);
            return;
        }
        style.FontWeightNumber = 400f;
        style.FontWeight = FontWeight.Normal;
    }

    /// <summary>Whether a token spells a weight number. A leading '+' is the same weight written
    /// longer (measured: '+500' reads back '500'), and the fraction a variable font answers is a
    /// weight too.</summary>
    private static bool TryWeightNumber(string token, out float weight)
    {
        weight = 0f;
        if (token.StartsWith("+", StringComparison.Ordinal)) token = token[1..];
        if (!float.TryParse(token, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed)) return false;
        if (float.IsNaN(parsed) || float.IsInfinity(parsed)) return false;
        if (parsed < 1 || parsed > 1000) return false;
        weight = parsed;
        return true;
    }

    /// <summary>The step the face selection takes for a weight the enum has no name for: the
    /// nearest of the nine, which is what the renderer has always been given.</summary>
    public static FontWeight NearestFontWeight(float weight)
        => (FontWeight)(int)Math.Clamp(Math.Round(weight / 100.0) * 100, 100, 900);

    /// <summary>The relative-weight table of CSS Fonts 4 §4.2, read at the thresholds the reference
    /// engine actually answers from. Measured at every parent from 1.5 to 999: 'bolder' is 400 below
    /// a 350 parent, 700 below a 550 one and 900 from there up, and 'lighter' is 100 up to a 500
    /// parent, 400 up to a 700 one and 700 beyond. A parent the table has already passed keeps its
    /// own weight, which is why a 999 answers 'bolder' with 999 and a 1.5 answers 'lighter' with
    /// 1.5 (both measured).</summary>
    public static float ResolveRelativeWeight(float parent, bool bolder)
    {
        if (bolder)
            return parent < 350 ? 400
                 : parent < 550 ? 700
                 : parent <= 900 ? 900
                 : parent;
        return parent <= 100 ? parent
             : parent <= 500 ? 100
             : parent <= 700 ? 400
             : 700;
    }

    public static FontWeight ParseFontWeight(string value)
    {
        var v = value.ToLowerInvariant().Trim();
        switch (v)
        {
            case "normal": return FontWeight.Normal;
            case "bold": return FontWeight.Bold;
            // Relative keywords need the parent's used weight for the CSS Fonts 4
            // table; with our face set they land on the nearest concrete step.
            case "bolder": return FontWeight.Bold;
            case "lighter": return FontWeight.Normal;
        }
        if (int.TryParse(v, out var n) && n >= 1 && n <= 1000)
        {
            // Snap to the nearest 100-step the enum can carry (1..1000 are valid).
            int step = (int)Math.Clamp((long)Math.Round(n / 100.0) * 100, 100, 900);
            return (FontWeight)step;
        }
        return FontWeight.Normal;
    }

    public static FontStyleType ParseFontStyle(string value) => ParseFontStyle(value, null);

    /// <summary>
    /// 'font-style' is either a keyword or 'oblique' with an angle (CSS Fonts 4 §3.2.2).
    /// The angle is kept so the renderer can synthesize that exact slant; plain 'oblique'
    /// leaves it unset, which means "use the family's own slanted face".
    /// </summary>
    public static FontStyleType ParseFontStyle(string value, ComputedStyle? style)
    {
        var token = value.Trim();
        if (token.Equals("italic", StringComparison.OrdinalIgnoreCase))
        {
            if (style != null) style.FontStyleObliqueDegrees = null;
            return FontStyleType.Italic;
        }
        if (token.Equals("oblique", StringComparison.OrdinalIgnoreCase))
        {
            if (style != null) style.FontStyleObliqueDegrees = null;
            return FontStyleType.Oblique;
        }
        if (token.StartsWith("oblique", StringComparison.OrdinalIgnoreCase) &&
            TryParseAngleDegrees(token["oblique".Length..].Trim(), out float degrees))
        {
            if (style != null) style.FontStyleObliqueDegrees = Math.Clamp(degrees, -90f, 90f);
            return FontStyleType.Oblique;
        }
        if (style != null) style.FontStyleObliqueDegrees = null;
        return FontStyleType.Normal;
    }

    private static bool TryParseAngleDegrees(string token, out float degrees)
    {
        degrees = 0;
        token = token.Trim().ToLowerInvariant();
        float number;
        try
        {
            if (token.EndsWith("grad")) number = float.Parse(token[..^4], System.Globalization.CultureInfo.InvariantCulture) * 0.9f;
            else if (token.EndsWith("turn")) number = float.Parse(token[..^4], System.Globalization.CultureInfo.InvariantCulture) * 360f;
            else if (token.EndsWith("rad")) number = float.Parse(token[..^3], System.Globalization.CultureInfo.InvariantCulture) * (180f / MathF.PI);
            else if (token.EndsWith("deg")) number = float.Parse(token[..^3], System.Globalization.CultureInfo.InvariantCulture);
            else return false;
        }
        catch (FormatException) { return false; }
        if (float.IsNaN(number) || float.IsInfinity(number)) return false;
        degrees = number;
        return true;
    }

    public static string ParseFontFamily(string value)
    {
        // Keep the FULL font-family list so the renderer can fall back through every specified
        // family instead of only the first one. Consumers that need a single family take the
        // first entry and strip the quotes themselves.
        //
        // The list is kept in the author's own spelling — case and quotes included, the
        // families separated by ', ' — because that is what a reference engine prints back out
        // of getComputedStyle (measured: font-family: "Times New Roman", Georgia) and because a
        // family name is a name: lowering it is not a harmless normalisation when the platform
        // matcher is looking for the string a face was installed under.
        var list = ShorthandExpander.JoinFamilyList(value);
        return list.Length > 0 ? list : Acrux.Core.Fonts.FontManager.StandardFontFamily;
    }

    public static float ParseLineHeight(string value, float fontSize)
    {
        if (value.EndsWith("px") && float.TryParse(value[..^2], out var px)) return px / fontSize;
        if (float.TryParse(value, out var num)) return num;
        return 1.2f;
    }

    /// <summary>
    /// The one place 'display' is written, so the flow-root marker can never drift from the
    /// display type it was parsed with (three call sites used to assign style.Display
    /// straight from the keyword list). A value the grammar rejects drops the whole
    /// declaration (CSS Values 3 §3.1): 'display: garbage' has to leave a span inline instead
    /// of silently blockifying it, which is what the old catch-all 'block' fallback did.
    /// </summary>
    public static void ApplyDisplay(ComputedStyle style, string value)
    {
        if (!TryParseDisplay(value, out var display, out var flowRoot)) return;
        style.Display = display;
        style.DisplayIsFlowRoot = flowRoot;
        style.DisplayText = ComputedDisplayText(value);
    }

    /// <summary>The computed 'display' text the layout's enum has no member for. A table box that
    /// sits on the line is still laid out as a table here, but the reference engine answers
    /// 'inline-table' for it, and a ruby box with the outer word written answers 'block ruby' —
    /// both measured. 'display: math' is not one of them: its computed value is the outer type the
    /// keyword stands for ('inline' when the page wrote nothing or wrote 'inline', measured), which
    /// is what the enum already says.</summary>
    private static string? ComputedDisplayText(string value)
    {
        if (TryParseDisplayParts(value, out var parts))
            return parts.Internal switch
            {
                3 when parts.InlineLevel => "inline-table",
                6 when parts.SaysBlock && !parts.InlineLevel => "block ruby",
                _ => null,
            };
        // A legacy keyword this engine lays out under another of the enum's members: 'inline-table'
        // is a table box here, but the reference engine answers the word the page wrote (measured).
        // 'ruby-base' and the two container keywords are the opposite: the engine lays them out as
        // block boxes AND answers 'block' (measured), so they keep the enum's word, not their own.
        var single = SplitDisplayTokens(value);
        return single.Length == 1
            && DisplayKeywords.TryGetValue(single[0], out var type)
            && DisplayKeepsAuthoredWord.Contains(single[0].ToLowerInvariant())
                ? single[0].ToLowerInvariant() : null;
    }

    /// <summary>Single-keyword display values the reference engine echoes back verbatim even though
    /// this engine lays them out under a different enum member (measured: 'inline-table' answers
    /// 'inline-table' though it is a table box here). The ruby keywords that lay out as block are
    /// deliberately absent — the reference answers 'block' for those, not their own spelling.</summary>
    private static readonly HashSet<string> DisplayKeepsAuthoredWord = new(StringComparer.OrdinalIgnoreCase)
    {
        "inline-table",
    };

    /// <summary>
    /// The 'display' grammar (CSS Display 3 §3). A single legacy keyword is still accepted;
    /// the modern form is an external keyword ('block' / 'inline'), one internal keyword
    /// ('flow', 'flow-root', 'table', 'flex', 'grid', 'ruby') and the 'list-item' addition,
    /// written in any order and with either the external or the internal one left out —
    /// 'block list-item', 'list-item block' and 'flow list-item' are the same box, and a bare
    /// 'flow' is 'block' (measured against the reference engine).
    /// </summary>
    /// <param name="flowRoot">
    /// 'flow-root' is reported as a marker next to the DisplayType instead of as a member of
    /// its own: ~70 layout sites test for DisplayType.Block, and 'display: inline flow-root'
    /// is an inline-block box in the reference engine anyway. The marker carries the distinct
    /// computed value and the new-formatting-context behaviour (CSS Display 3 §4).
    /// </param>
    public static bool TryParseDisplay(string value, out DisplayType display, out bool flowRoot)
    {
        if (TryParseDisplayParts(value, out var parts))
        {
            DisplayFromParts(parts, out display, out flowRoot);
            return true;
        }
        display = default;
        flowRoot = false;
        var tokens = SplitDisplayTokens(value);
        // The hyphenated legacy keywords ('none', 'contents', 'inline-block', 'table-row',
        // ...) have no modern spelling, so they are the only single-token values left.
        return tokens.Length == 1 && DisplayKeywords.TryGetValue(tokens[0], out display);
    }

    /// <summary>
    /// The three axes the modern grammar (CSS Display 3 §3) is written on: an external keyword
    /// ('block' / 'inline'), an internal keyword ('flow', 'flow-root', 'table', 'flex', 'grid',
    /// 'ruby', 'math') and the 'list-item' addition. The layout type and the canonical text are
    /// both derived from this, so they cannot drift apart. 'SaysBlock' records whether the page
    /// wrote the 'block' external keyword, which two of the internal keywords keep in their own
    /// spelling ('block ruby', 'block math') even though 'block' is the type they mean by default
    /// (measured for the pair 'display: ruby' and 'display: block ruby', which read back
    /// differently).
    /// </summary>
    public readonly struct DisplayParts
    {
        public readonly bool InlineLevel;
        public readonly bool SaysBlock;
        /// <summary>1 flow, 2 flow-root, 3 table, 4 flex, 5 grid, 6 ruby, 7 math; never 0.</summary>
        public readonly int Internal;
        public readonly bool ListItem;

        public DisplayParts(bool inlineLevel, bool saysBlock, int @internal, bool listItem)
        {
            InlineLevel = inlineLevel;
            SaysBlock = saysBlock;
            Internal = @internal;
            ListItem = listItem;
        }
    }

    /// <summary>Decodes the modern multi-keyword form. A single legacy keyword is not a
    /// parts value and is left to <see cref="TryParseDisplay"/>.</summary>
    public static bool TryParseDisplayParts(string value, out DisplayParts parts)
    {
        parts = default;
        var tokens = SplitDisplayTokens(value);
        if (tokens.Length == 0) return false;

        // 'run-in' has no box model in this engine, so it is not accepted.
        int external = 0;    // 1 = block, 2 = inline
        int internal_ = 0;   // 0 = absent, fills in 'flow' below
        bool listItem = false;
        foreach (var raw in tokens)
        {
            switch (raw.ToLowerInvariant())
            {
                case "block": if (external != 0) return false; external = 1; break;
                case "inline": if (external != 0) return false; external = 2; break;
                case "flow": if (internal_ != 0) return false; internal_ = 1; break;
                case "flow-root": if (internal_ != 0) return false; internal_ = 2; break;
                case "table": if (internal_ != 0) return false; internal_ = 3; break;
                case "flex": if (internal_ != 0) return false; internal_ = 4; break;
                case "grid": if (internal_ != 0) return false; internal_ = 5; break;
                case "ruby": if (internal_ != 0) return false; internal_ = 6; break;
                // CSS MathML Core §5.3 with CSS Display 3 §3: 'math' is an internal keyword of its
                // own, and the box it means sits on the line unless the page says otherwise.
                case "math": if (internal_ != 0) return false; internal_ = 7; break;
                case "list-item": if (listItem) return false; listItem = true; break;
                default: return false;
            }
        }
        // An external keyword on its own is a legacy value, and two of anything the grammar
        // only allows once ('block block', 'flow flow-root') never reaches here. 'list-item'
        // needs an outer display type of 'flow' (CSS Display 3 §3.2), so it pairs with
        // 'flow'/'flow-root' only — 'flex list-item' is dropped, as the reference engine does.
        if (listItem && internal_ != 0 && internal_ != 1 && internal_ != 2) return false;
        if (internal_ == 0 && !listItem) return false;
        // Without an internal keyword the grammar fills in 'flow'; without an external one the
        // box is block-level.
        parts = new DisplayParts(external == 2, external == 1, internal_ == 0 ? 1 : internal_, listItem);
        return true;
    }

    private static void DisplayFromParts(DisplayParts parts, out DisplayType display, out bool flowRoot)
    {
        flowRoot = parts.Internal == 2;
        // 'inline flow-root' is an inline-level atomic box that establishes a formatting
        // context, which is exactly 'inline-block'; the reference engine reports it as such.
        if (parts.InlineLevel && parts.Internal == 2)
        {
            display = DisplayType.InlineBlock;
            flowRoot = false;
            return;
        }
        display = parts.Internal switch
        {
            1 => parts.ListItem ? DisplayType.ListItem
                : parts.InlineLevel ? DisplayType.Inline : DisplayType.Block,
            2 => parts.ListItem ? DisplayType.ListItem : DisplayType.Block,
            3 => parts.InlineLevel ? DisplayType.InlineTable : DisplayType.Table,
            4 => parts.InlineLevel ? DisplayType.InlineFlex : DisplayType.Flex,
            5 => parts.InlineLevel ? DisplayType.InlineGrid : DisplayType.Grid,
            6 => DisplayType.Ruby,
            // CSS MathML Core §5.3: a display:math box is inline-level unless the page puts it on
            // its own line (measured: 'display: math' computes 'inline').
            7 => parts.SaysBlock && !parts.InlineLevel ? DisplayType.Block : DisplayType.Inline,
            _ => DisplayType.Block
        };
    }

    /// <summary>
    /// The text the reference engine serialises a 'display' declaration back as. It stores
    /// the parsed value rather than the author's characters, so keywords that were left out
    /// or written in another order come back in their canonical place, and a value a legacy
    /// keyword already spells stays spelled that one word (measured: 'display: block flow
    /// list-item' reads back as 'list-item', 'display: list-item flow-root' as
    /// 'flow-root list-item', 'display: FLOW' as 'block').
    /// </summary>
    public static bool TryCanonicalDisplayText(string value, out string text)
    {
        if (TryParseDisplayParts(value, out var parts))
        {
            text = CanonicalDisplayText(parts);
            return true;
        }
        var tokens = SplitDisplayTokens(value);
        if (tokens.Length == 1 && DisplayKeywords.TryGetValue(tokens[0], out _))
        {
            text = tokens[0].ToLowerInvariant();
            return true;
        }
        text = value;
        return false;
    }

    private static string CanonicalDisplayText(DisplayParts parts)
    {
        // 'block' is the default external type, so it never appears in the canonical text.
        bool inline = parts.InlineLevel;
        return parts.Internal switch
        {
            1 => parts.ListItem
                ? (inline ? "inline list-item" : "list-item")
                : (inline ? "inline" : "block"),
            2 => parts.ListItem
                ? (inline ? "inline flow-root list-item" : "flow-root list-item")
                : (inline ? "inline-block" : "flow-root"),
            3 => inline ? "inline-table" : "table",
            4 => inline ? "inline-flex" : "flex",
            5 => inline ? "inline-grid" : "grid",
            // 'ruby' has no inline-level spelling (measured: 'display: inline ruby' reads
            // back as 'ruby'), and 'list-item' cannot pair with it. A block ruby box is the one
            // case the outer word survives: the reference engine keeps both words for
            // 'display: block ruby' while a page that wrote only 'ruby' reads back one word
            // (measured, the pair).
            6 => parts.SaysBlock && !inline ? "block ruby" : "ruby",
            7 => parts.SaysBlock && !inline ? "block math" : "math",
        };
    }

    private static string[] SplitDisplayTokens(string value) =>
        value.Split(new[] { ' ', '\t', '\r', '\n', '\f' }, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Single-keyword 'display' values, the set the legacy grammar accepts.</summary>
    private static readonly Dictionary<string, DisplayType> DisplayKeywords =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["block"] = DisplayType.Block,
            ["inline"] = DisplayType.Inline,
            ["inline-block"] = DisplayType.InlineBlock,
            ["flex"] = DisplayType.Flex,
            ["inline-flex"] = DisplayType.InlineFlex,
            ["grid"] = DisplayType.Grid,
            ["inline-grid"] = DisplayType.InlineGrid,
            ["list-item"] = DisplayType.ListItem,
            ["table"] = DisplayType.Table,
            // inline-table is an inline-level table box; the layout routes it through the
            // table algorithm as an atomic inline (CSS Display 3 §3 / CSS 2.1 §9.2.4).
            ["inline-table"] = DisplayType.InlineTable,
            ["table-row"] = DisplayType.TableRow,
            ["table-cell"] = DisplayType.TableCell,
            ["table-header-group"] = DisplayType.TableHeaderGroup,
            ["table-row-group"] = DisplayType.TableRowGroup,
            ["table-footer-group"] = DisplayType.TableFooterGroup,
            ["table-caption"] = DisplayType.TableCaption,
            ["table-column-group"] = DisplayType.TableColumnGroup,
            ["table-column"] = DisplayType.TableColumn,
            ["flow-root"] = DisplayType.Block,
            ["ruby"] = DisplayType.Ruby,
            // CSS Display 3 §3.1: the ruby annotation keywords. Only 'ruby-text' keeps its own
            // name on the computed surface (measured: <rt> computes 'ruby-text'); 'ruby-base' and
            // the two container keywords are laid out as block boxes, which is the computed value
            // the reference engine reports for them.
            ["ruby-text"] = DisplayType.RubyText,
            // 'ruby-base' and the two container keywords lay out as block boxes and the reference
            // engine answers 'block' for them (measured), so they map straight to Block rather than
            // keeping a spelling of their own.
            ["ruby-base"] = DisplayType.Block,
            ["ruby-text-container"] = DisplayType.Block,
            ["ruby-base-container"] = DisplayType.Block,
            ["none"] = DisplayType.None,
            ["contents"] = DisplayType.Contents,
        };

    public static PositionType ParsePosition(string value) => value.ToLowerInvariant() switch
    {
        "relative" => PositionType.Relative,
        "absolute" => PositionType.Absolute,
        "fixed" => PositionType.Fixed,
        "sticky" => PositionType.Sticky,
        _ => PositionType.Static
    };

    public static FloatType ParseFloat(string value) =>
        Acrux.Core.Dom.CssFloatKeywords.TryParseFloat(value, out var f) ? f : FloatType.None;

    public static ClearType ParseClear(string value) =>
        Acrux.Core.Dom.CssFloatKeywords.TryParseClear(value, out var c) ? c : ClearType.None;

    /// <summary>'text-align' (CSS Text 3 §5.1) with the four legacy '-webkit-' spellings the
    /// reference engine still takes. 'left', 'right' and 'center' align the line the way their
    /// unprefixed twin does and print their own word on the computed surface, which the children that
    /// inherit it then print too (measured: a child of 'text-align: -webkit-center' computes
    /// '-webkit-center'). 'match-parent' is the alignment the element already carries from its parent,
    /// with its logical keyword resolved to the physical side the *parent's* direction says — a plain
    /// ltr child computes 'left', not 'start', an rtl parent gives 'right', and an element that writes
    /// 'direction: rtl' beside it still computes 'left' under an ltr parent (all measured). The modern
    /// names 'match-parent' and 'justify-all' are refused, so they never reach here.</summary>
    public static void ApplyTextAlign(ComputedStyle style, string value)
    {
        var word = value.Trim().ToLowerInvariant();
        switch (word)
        {
            case "-webkit-left":
            case "-webkit-right":
            case "-webkit-center":
                style.SetTextAlign(ParseTextAlign(word[8..]), word);
                return;
            case "-webkit-match-parent":
                // Both halves of the pair are already the parent's: 'text-align' and the direction it
                // came from are inherited. Only a logical keyword has to be said in physical words.
                bool parentRtl = string.Equals(style.ParentDirection, "rtl",
                    StringComparison.OrdinalIgnoreCase);
                style.TextAlign = style.TextAlign switch
                {
                    TextAlignType.Start => parentRtl ? TextAlignType.Right : TextAlignType.Left,
                    TextAlignType.End => parentRtl ? TextAlignType.Left : TextAlignType.Right,
                    var carried => carried,
                };
                return;
        }
        style.SetTextAlign(ParseTextAlign(word));
    }

    public static TextAlignType ParseTextAlign(string value) => value.ToLowerInvariant() switch
    {
        "left" => TextAlignType.Left,
        "right" => TextAlignType.Right,
        "center" => TextAlignType.Center,
        "justify" => TextAlignType.Justify,
        "start" => TextAlignType.Start,
        "end" => TextAlignType.End,
        _ => TextAlignType.Start
    };

    public static TextDecorationType ParseTextDecoration(string value) => value.ToLowerInvariant() switch
    {
        "underline" => TextDecorationType.Underline,
        "overline" => TextDecorationType.Overline,
        "line-through" => TextDecorationType.LineThrough,
        "none" => TextDecorationType.None,
        _ => TextDecorationType.None
    };

    /// <summary>
    /// 'vertical-align' takes the keyword set or a length/percentage (CSS 2.1
    /// §10.8.1). A percentage refers to the element's own line-height, which is
    /// only known at layout time, so it is kept as a fraction and flagged as
    /// Percentage; a length is resolved to pixels here.
    /// </summary>
    public static void ApplyVerticalAlign(ComputedStyle style, string value)
    {
        var token = value.Trim();
        style.VerticalAlignIsAuthored = true;
        var keyword = ParseVerticalAlign(token);
        if (keyword != VerticalAlignType.Baseline
            || token.Equals("baseline", StringComparison.OrdinalIgnoreCase))
        {
            style.VerticalAlign = keyword;
            style.VerticalAlignOffsetPx = null;
            return;
        }

        if (Length.TryParse(token, out var length))
        {
            if (length is PercentLength percent)
            {
                style.VerticalAlign = VerticalAlignType.Percentage;
                style.VerticalAlignOffsetPx = percent.Value;
            }
            else
            {
                style.VerticalAlign = VerticalAlignType.Length;
                style.VerticalAlignOffsetPx = length.ToPixels(style.FontSize, style.RootFontSizeOrInitial, 0, 0);
            }
        }
    }

    public static VerticalAlignType ParseVerticalAlign(string value) => value.ToLowerInvariant() switch
    {
        "top" => VerticalAlignType.Top,
        "bottom" => VerticalAlignType.Bottom,
        "middle" => VerticalAlignType.Middle,
        "sub" => VerticalAlignType.Sub,
        "super" => VerticalAlignType.Super,
        "text-top" => VerticalAlignType.TextTop,
        "text-bottom" => VerticalAlignType.TextBottom,
        _ => VerticalAlignType.Baseline
    };

    /// <summary>'white-space' is a shorthand of the collapse/mode/style triple
    /// (CSS Text 4 §1). The shorthand writes all three plus the effective mode layout
    /// consumes; a longhand writes its own field and re-derives the mode.</summary>
    private static void ApplyWhiteSpaceShorthand(ComputedStyle style, string value)
    {
        // CSS Text 4 §1: the shorthand says the two axes the longhands hold, whichever way they were
        // written — 'nowrap preserve' is 'pre' and not a collapsing 'nowrap' — and a text the grammar
        // has refused leaves the property standing as it was.
        if (Css.CssValueGrammar.WhiteSpaceParts(value) is not { } parts) return;
        style.WhiteSpaceCollapse = parts.Collapse switch
        {
            "preserve" => WhiteSpaceCollapseType.Preserve,
            "preserve-breaks" => WhiteSpaceCollapseType.PreserveBreaks,
            "break-spaces" => WhiteSpaceCollapseType.BreakSpaces,
            _ => WhiteSpaceCollapseType.Collapse,
        };
        style.TextWrapMode = parts.Mode == "nowrap"
            ? TextWrapModeType.NoWrap : TextWrapModeType.Wrap;
        // The mode the layout reads is derived from the pair, never written beside it: that is the
        // one way 'white-space' and the two longhands cannot disagree about what the box does.
        RecomputeEffectiveWhiteSpace(style);
    }

    /// <summary>Re-derive the effective 'white-space' mode from the triple after a
    /// longhand changed. 'preserve' + 'wrap' is ambiguous by spec (it is both 'pre-wrap'
    /// and 'break-spaces'), so an already-effective 'break-spaces' is kept rather than
    /// silently downgraded — the shorthand is the only way to ask for it.</summary>
    private static void RecomputeEffectiveWhiteSpace(ComputedStyle style)
    {
        style.WhiteSpace = (style.WhiteSpaceCollapse, style.TextWrapMode) switch
        {
            (WhiteSpaceCollapseType.Collapse, TextWrapModeType.NoWrap) => WhiteSpaceMode.Nowrap,
            (WhiteSpaceCollapseType.Collapse, _) => WhiteSpaceMode.Normal,
            (WhiteSpaceCollapseType.Preserve, TextWrapModeType.NoWrap) => WhiteSpaceMode.Pre,
            (WhiteSpaceCollapseType.Preserve, _) => WhiteSpaceMode.PreWrap,
            (WhiteSpaceCollapseType.BreakSpaces, TextWrapModeType.NoWrap) => WhiteSpaceMode.Pre,
            (WhiteSpaceCollapseType.BreakSpaces, _) => WhiteSpaceMode.BreakSpaces,
            // 'pre-line' is the collapsing half of this pair, and the wrapping half is said by
            // 'TextWrapMode' itself — the layout asks both, so no third mode is needed for a pair
            // no single word holds (measured: 'white-space: nowrap preserve-breaks' collapses the
            // double space to one and still keeps the newline).
            (WhiteSpaceCollapseType.PreserveBreaks, TextWrapModeType.NoWrap) => WhiteSpaceMode.PreLine,
            (WhiteSpaceCollapseType.PreserveBreaks, _) => WhiteSpaceMode.PreLine,
            (WhiteSpaceCollapseType.Discard, TextWrapModeType.NoWrap) => WhiteSpaceMode.Nowrap,
            _ => WhiteSpaceMode.Normal,
        };
        SyncTextWrapString(style);
    }

    /// <summary>Layout reads the legacy 'text-wrap' string for 'balance'/'pretty'; keep
    /// it consistent with the modular fields so both spellings drive the same code.</summary>
    private static void SyncTextWrapString(ComputedStyle style) =>
        style.TextWrap = style.TextWrapStyle switch
        {
            TextWrapStyleType.Balanced => "balance",
            TextWrapStyleType.Pretty => "pretty",
            TextWrapStyleType.Stable => "stable",
            _ => style.TextWrapMode == TextWrapModeType.NoWrap ? "nowrap" : "normal",
        };

    public static WhiteSpaceMode ParseWhiteSpace(string value) => value.ToLowerInvariant() switch
    {
        "nowrap" => WhiteSpaceMode.Nowrap,
        "pre" => WhiteSpaceMode.Pre,
        "pre-wrap" => WhiteSpaceMode.PreWrap,
        "pre-line" => WhiteSpaceMode.PreLine,
        "break-spaces" => WhiteSpaceMode.BreakSpaces,
        _ => WhiteSpaceMode.Normal
    };

    public static WordBreakMode ParseWordBreak(string value) => value.ToLowerInvariant() switch
    {
        "break-all" => WordBreakMode.BreakAll,
        "break-word" => WordBreakMode.BreakWord,
        "keep-all" => WordBreakMode.KeepAll,
        "auto-phrase" => WordBreakMode.AutoPhrase,
        _ => WordBreakMode.Normal
    };

    public static OverflowWrapMode ParseOverflowWrap(string value) => value.ToLowerInvariant() switch
    {
        "break-word" => OverflowWrapMode.BreakWord,
        "anywhere" => OverflowWrapMode.Anywhere,
        _ => OverflowWrapMode.Normal
    };

    public static VisibilityType ParseVisibility(string value) => value.ToLowerInvariant() switch
    {
        "hidden" => VisibilityType.Hidden,
        "collapse" => VisibilityType.Collapse,
        _ => VisibilityType.Visible
    };

    /// <summary>
    /// Store one of the comma-list mask longhands: validate every layer, keep the first layer in
    /// the scalar field (so single-layer masks keep their existing path) and the whole list when
    /// there is more than one. A single invalid layer rejects the entire declaration, which is
    /// what the '&lt;layer&gt;#' grammar means.
    /// </summary>
    private static void ApplyMaskLayers(ComputedStyle style, string value, bool allowNoClip,
        Action<ComputedStyle, string> setScalar, Action<ComputedStyle, List<string>?>? setList,
        Func<string, bool> validEntry)
    {
        var entries = Acrux.Core.Css.MaskLayerParser.SplitTopLevel(value, ',');
        if (entries.Count == 0) return;
        foreach (var entry in entries)
            if (!validEntry(entry)) return;

        var normalized = entries.Select(e => e.Trim().ToLowerInvariant()).ToList();
        setScalar(style, normalized[0]);
        if (setList != null) setList(style, normalized.Count > 1 ? normalized : null);
    }

    /// <summary>'mask-size' (CSS Masking 1 §9): 'auto', one of the two fit keywords, or one or
    /// two lengths/percentages. Anything else is an invalid declaration and leaves the property
    /// alone — the reference engine reports 'auto' for 'mask-size: bogus', not the typo.</summary>
    public static bool IsMaskSize(string value)
    {
        var tokens = (value ?? string.Empty).Trim()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0 || tokens.Length > 2) return false;
        foreach (var t in tokens)
        {
            var lower = t.ToLowerInvariant();
            if (lower is "auto" or "contain" or "cover") continue;
            // Length.Parse never answers null — an unknown word comes back as a length of zero —
            // so validity has to be decided on the token's shape, not by parsing it.
            if (!IsLengthOrPercentageToken(t)) return false;
        }
        // 'contain'/'cover' are single-keyword values and cannot stand beside anything.
        if (tokens.Length == 2 && tokens.Any(t => t.Equals("contain", StringComparison.OrdinalIgnoreCase)
                                               || t.Equals("cover", StringComparison.OrdinalIgnoreCase)))
            return false;
        return true;
    }

    /// <summary>'&lt;length&gt; | &lt;percentage&gt;' by shape: a sign, a number, then a known unit or '%'.
    /// Deliberately stricter than the length parser, which is forgiving by design and would read
    /// any bare word as zero.</summary>
    public static bool IsLengthOrPercentageToken(string token)
    {
        token = (token ?? string.Empty).Trim();
        if (token.Length == 0) return false;
        if (token.EndsWith("%", StringComparison.Ordinal))
            return double.TryParse(token[..^1], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out _);
        int i = 0;
        if (token[0] == '+' || token[0] == '-') i = 1;
        int digits = i;
        bool dot = false;
        for (; i < token.Length; i++)
        {
            if (char.IsAsciiDigit(token[i])) continue;
            if (token[i] == '.' && !dot) { dot = true; continue; }
            break;
        }
        if (i == digits) return false;                       // no number at all
        var number = token[..i];
        var unit = token[i..].ToLowerInvariant();
        if (double.TryParse(number, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out _) is false) return false;
        return unit.Length == 0 ? double.TryParse(number, System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out var zero) && zero == 0   // CSS '0' without a unit
               : unit is "px" or "em" or "rem" or "ex" or "ch" or "vw" or "vh" or "vmin" or "vmax"
                   or "cm" or "mm" or "q" or "in" or "pt" or "pc" or "lh" or "rlh"
                   or "svw" or "svh" or "lvw" or "lvh" or "dvw" or "dvh"
                   or "vi" or "vb" or "cqw" or "cqh" or "cqi" or "cqb" or "cqmin" or "cqmax";
    }

    /// <summary>'mask-repeat' (CSS Masking 1 §9.3): per layer, one or two repeat keywords —
    /// the two-token form names the horizontal and vertical axis separately, and the reference
    /// engine collapses identical axes back to one keyword on output.</summary>
    public static bool IsMaskRepeat(string value)
    {
        var layers = SplitCommaTokens(value);
        if (layers.Count == 0) return false;
        var allowed = new[] { "repeat-x", "repeat-y", "repeat", "no-repeat", "space", "round" };
        foreach (var layer in layers)
        {
            var axes = layer.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (axes.Length is 0 or > 2) return false;
            // 'repeat-x'/'repeat-y' are single-axis values and take no second token.
            if (axes.Length == 2
                && (axes[0].Equals("repeat-x", StringComparison.OrdinalIgnoreCase)
                    || axes[0].Equals("repeat-y", StringComparison.OrdinalIgnoreCase)))
                return false;
            if (!axes.All(a => allowed.Any(k => a.Equals(k, StringComparison.OrdinalIgnoreCase)))) return false;
        }
        return true;
    }

    /// <summary>A comma list drawn from one keyword set (each layer may name its own value).</summary>
    public static bool IsKeywordList(string value, params string[] allowed) =>
        SplitCommaTokens(value).Count > 0
        && SplitCommaTokens(value).All(t => allowed.Any(a => t.Equals(a, StringComparison.OrdinalIgnoreCase)));

    /// <summary>'mask-origin' / 'mask-clip': a comma list of geometry boxes. Only 'mask-clip'
    /// also accepts 'no-clip' (CSS Masking 1 §9.1/§11).</summary>
    public static bool IsMaskBoxList(string value, bool allowNoClip)
    {
        var boxes = new[] { "border-box", "padding-box", "content-box", "fill-box", "stroke-box", "view-box" };
        var tokens = SplitCommaTokens(value);
        return tokens.Count > 0 && tokens.All(t =>
            (allowNoClip && t.Equals("no-clip", StringComparison.OrdinalIgnoreCase))
            || boxes.Any(b => t.Equals(b, StringComparison.OrdinalIgnoreCase)));
    }

    private static List<string> SplitCommaTokens(string value) =>
        (value ?? string.Empty).Split(',')
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .ToList();

    /// <summary>The keyword set of 'pointer-events' (CSS UI 4 §11 plus SVG 2's
    /// 'bounding-box'). Anything else is an invalid declaration rather than a value, so the
    /// property stays at its initial 'auto' — the reference engine drops the typo.</summary>
    public static bool IsPointerEventsKeyword(string value) =>
        value.Trim().ToLowerInvariant() is "auto" or "none" or "visiblepainted" or "visiblefill"
            or "visiblestroke" or "visible" or "painted" or "fill" or "stroke" or "all"
            or "bounding-box";

    /// <summary>Which values make the box a scroll container (CSS Overflow 3 §3.3):
    /// 'visible' and 'clip' do not; 'hidden', 'auto' and 'scroll' do.</summary>
    internal static bool IsScrollContainerOverflow(OverflowType o) =>
        o is OverflowType.Hidden or OverflowType.Auto or OverflowType.Scroll;

    /// <summary>Ordering used to collapse a mixed pair into the single 'Overflow'
    /// field. 'clip' sits between 'visible' and 'hidden': it clips, but scrolls on
    /// neither axis.</summary>
    internal static int OverflowSeverity(OverflowType o) => o switch
    {
        OverflowType.Visible => 0,
        OverflowType.Clip => 1,
        OverflowType.Hidden => 2,
        _ => 3,
    };

    public static OverflowType ParseOverflow(string value) => value.ToLowerInvariant() switch
    {
        "hidden" => OverflowType.Hidden,
        "scroll" => OverflowType.Scroll,
        "auto" => OverflowType.Auto,
        // CSS Overflow 3 §3.3. Before this case existed, 'clip' fell through to
        // 'Visible' — so the declaration parsed, matched, and the box stopped clipping
        // at all, which is the opposite of what the keyword asks for.
        "clip" => OverflowType.Clip,
        // CSS Overflow 3 §3.4: the scrollbar-inflation keyword of the same family is accepted,
        // behaves as 'auto', and is reported as 'auto' — the box scrolls and the computed value
        // says which of the two scrollings it is
        // (measured: 'overflow-x: overlay' echoes 'overlay' and computes 'auto').
        "overlay" => OverflowType.Auto,
        _ => OverflowType.Visible
    };

    public static BackgroundRepeat ParseBackgroundRepeat(string value)
    {
        var parts = value.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1)
            return SingleRepeat(parts[0]);
        if (parts.Length >= 2)
        {
            var (x, y) = (parts[0], parts[1]);
            if (x == y)
                return SingleRepeat(x);
            if ((x, y) == ("repeat", "no-repeat")) return BackgroundRepeat.RepeatX;
            if ((x, y) == ("no-repeat", "repeat")) return BackgroundRepeat.RepeatY;
            // Mixed one-value axes (e.g. "round no-repeat") keep the x-axis mode
            // rather than dropping tiling entirely.
            return SingleRepeat(x);
        }
        return BackgroundRepeat.Repeat;
    }

    private static BackgroundRepeat SingleRepeat(string keyword) => keyword switch
    {
        "repeat-x" => BackgroundRepeat.RepeatX,
        "repeat-y" => BackgroundRepeat.RepeatY,
        "no-repeat" => BackgroundRepeat.NoRepeat,
        "round" => BackgroundRepeat.Round,
        "space" => BackgroundRepeat.Space,
        _ => BackgroundRepeat.Repeat
    };

    public static BackgroundAttachment ParseBackgroundAttachment(string value) => value.ToLowerInvariant() switch
    {
        "fixed" => BackgroundAttachment.Fixed,
        "local" => BackgroundAttachment.Local,
        _ => BackgroundAttachment.Scroll
    };

    public static void ParseBackgroundPosition(string value, ComputedStyle style)
    {
        // CSS Position 3 §5.2 through the one matcher the shorthand's <bg-position> uses as
        // well, so the two cannot drift: 'left 10px' is the pair (0%, 10px) while
        // 'left 10px top 20px' is an edge with the offset measured from it. A token list the
        // grammar does not read leaves the box on the position it already had.
        if (!ShorthandExpander.TryMatchBackgroundPosition(
                ShorthandExpander.SplitShorthand(value), out var x, out var y))
            return;
        style.BackgroundPositionX = ResolvePositionAxis(x, horizontal: true);
        style.BackgroundPositionY = ResolvePositionAxis(y, horizontal: false);
    }

    /// <summary>The offset one matched axis of a &lt;position&gt; carries. An axis the value never
    /// mentions is the middle of the box, a near edge without an offset is its start, a far edge
    /// without one is 100%, and a far edge with an offset is the distance measured inwards from
    /// it — which the reference engine prints as the arithmetic it is ('right 10px' is
    /// 'calc(100% - 10px)') except when the offset is a percentage, which folds onto the near
    /// edge while it is still a fraction ('right 10%' is '90%', measured).</summary>
    public static Length? ResolvePositionAxis(ShorthandExpander.PositionAxis axis, bool horizontal)
    {
        if (!axis.Present) return new PercentLength(0.5f);
        if (axis.Edge == null) return ParseLengthToken(axis.Offset!);
        if (IsPositionKeyword(axis.Edge, "center")) return new PercentLength(0.5f);
        var far = horizontal
            ? IsPositionKeyword(axis.Edge, "right")
            : IsPositionKeyword(axis.Edge, "bottom");
        if (!far) return axis.Offset == null ? new PercentLength(0) : ParseLengthToken(axis.Offset);
        if (axis.Offset == null) return new PercentLength(1);
        var offset = ParseLengthToken(axis.Offset);
        return offset is PercentLength percent
            ? new PercentLength(1f - percent.Value)
            : new FarEdgeLength(offset);
    }

    private static bool IsPositionKeyword(string token, string keyword) =>
        token.Equals(keyword, StringComparison.OrdinalIgnoreCase);

    /// <summary>A &lt;length-percentage&gt; the position grammar has already accepted. CSS units are
    /// case-insensitive — '10PX' is the 10px the reference engine reports — and this engine's
    /// length parser reads only the lowercase spellings, so the token is put into that shape
    /// first; a math function keeps its own spelling, which is what it reads back as.</summary>
    private static Length ParseLengthToken(string token) => Length.Parse(token.ToLowerInvariant());

    /// <summary>'background-position' as the longhand it is: a list with one entry per layer,
    /// and it writes BOTH axis lists, because the two axes are longhands of their own that the
    /// position shorthand fills (CSS Backgrounds 3 §4.1.1.1).</summary>
    private static void ApplyBackgroundPositionLonghand(string value, ComputedStyle style)
    {
        var xs = new List<Length?>();
        var ys = new List<Length?>();
        foreach (var layer in SplitCommaOutsideParens(value))
        {
            var scratch = new ComputedStyle();
            ParseBackgroundPosition(layer.Trim(), scratch);
            xs.Add(scratch.BackgroundPositionX);
            ys.Add(scratch.BackgroundPositionY);
        }
        if (xs.Count == 0) return;
        style.BackgroundPositionXLayers = xs.Count > 1 ? xs : null;
        style.BackgroundPositionYLayers = ys.Count > 1 ? ys : null;
        style.BackgroundPositionX = xs[0];
        style.BackgroundPositionY = ys[0];
        SyncBackgroundPositionLayers(style);
    }

    /// <summary>'background-position-x' / '-y': one axis's own list, leaving the other axis of
    /// every layer exactly as the box had it (measured: a box positioned '7px 9px' that is then
    /// given 'background-position-x: 90%' reads back as '90% 9px').</summary>
    private static void ApplyBackgroundPositionAxisLonghand(string value, ComputedStyle style, bool horizontal)
    {
        var axisValues = new List<Length?>();
        foreach (var layer in SplitCommaOutsideParens(value))
        {
            if (!ShorthandExpander.TryMatchBackgroundPositionAxis(layer.Trim(), horizontal, out var axis))
                return;
            axisValues.Add(ResolvePositionAxis(axis, horizontal));
        }
        if (axisValues.Count == 0) return;
        var list = axisValues.Count > 1 ? axisValues : null;
        if (horizontal)
        {
            style.BackgroundPositionXLayers = list;
            style.BackgroundPositionX = axisValues[0];
        }
        else
        {
            style.BackgroundPositionYLayers = list;
            style.BackgroundPositionY = axisValues[0];
        }
        SyncBackgroundPositionLayers(style);
    }

    /// <summary>The per-layer pairs the painter indexes, rebuilt from the two axis lists: each
    /// axis cycles against the other on its own (CSS Backgrounds 3 §2), so a box with
    /// 'background-position-x: 10px, 20px' and 'background-position-y: 5px' positions its layers
    /// '10px 5px, 20px 5px'.</summary>
    private static void SyncBackgroundPositionLayers(ComputedStyle style)
    {
        var xs = style.BackgroundPositionXLayers;
        var ys = style.BackgroundPositionYLayers;
        int count = Math.Max(xs?.Count ?? 1, ys?.Count ?? 1);
        if (count < 2)
        {
            style.BackgroundPositionLayers = null;
            return;
        }
        var layers = new List<BackgroundPositionLayer>(count);
        for (int i = 0; i < count; i++)
            layers.Add(new BackgroundPositionLayer
            {
                X = xs == null ? style.BackgroundPositionX : xs[i % xs.Count],
                Y = ys == null ? style.BackgroundPositionY : ys[i % ys.Count],
            });
        style.BackgroundPositionLayers = layers;
    }

    public static void ParseBackgroundSize(string value, ComputedStyle style)
    {
        if (IsPositionKeyword(value, "cover")) { style.BackgroundSize = BackgroundSizeType.Cover; return; }
        if (IsPositionKeyword(value, "contain")) { style.BackgroundSize = BackgroundSizeType.Contain; return; }
        if (IsPositionKeyword(value, "auto")) { style.BackgroundSize = BackgroundSizeType.Auto; return; }

        var parts = ShorthandExpander.SplitShorthand(value).ToArray();
        if (parts.Length > 0 && !IsPositionKeyword(parts[0], "auto"))
            style.BackgroundSizeWidth = ParseLengthToken(parts[0]);
        if (parts.Length > 1 && !IsPositionKeyword(parts[1], "auto"))
            style.BackgroundSizeHeight = ParseLengthToken(parts[1]);
        style.BackgroundSize = BackgroundSizeType.Length;
    }

    /// <summary>
    /// Split a comma-separated image layer list, normalizing each layer. An
    /// empty url() / url("") is invalid at computed-value time, so the layer
    /// becomes 'none' (CSS Values 3 §10.8).
    /// </summary>
    private static List<string>? ParseImageLayerList(string value)
    {
        if (value.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
            return null;
        var layers = SplitCommaOutsideParens(value).Select(s => s.Trim()).ToList();
        for (int i = 0; i < layers.Count; i++)
        {
            if (IsUrlWithoutAddress(layers[i]))
                layers[i] = "none";
        }
        return layers;
    }

    /// <summary>True for 'url()', 'url("")', "url(' ')" — a url token with no address.</summary>
    public static bool IsUrlWithoutAddress(string value)
    {
        var trimmed = value.Trim();
        if (!trimmed.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
            return false;
        var close = trimmed.IndexOf(')');
        if (close < 0)
            return false;
        var inner = trimmed[4..close].Trim().Trim('"', '\'').Trim();
        return inner.Length == 0;
    }

    /// <summary>'transition' and 'animation' as the cascade applies a shorthand whose text only
    /// became a value after substitution: the longhands the expansion names, written through the
    /// same appliers a longhand declaration goes through. An expansion with nothing in it is a value
    /// the grammar rejected, and a rejected declaration resets none of its longhands either.</summary>
    private static void ApplyExpandedShorthand(string name, string value, ComputedStyle style)
    {
        var expanded = ShorthandExpander.ExpandProperty(name, value);
        if (expanded.Count == 0) return;
        foreach (var kv in expanded)
            Apply(style, kv.Key, kv.Value);
    }

    /// <summary>
    /// 'background' as the cascade applies it: the longhands the shorthand expands to, written
    /// through the same applier a longhand declaration goes through. The layer model — one
    /// position, size, repeat and box per image layer, each cycling against the others — lives
    /// in those appliers, so a shorthand parsed by a second grammar of its own can only drift
    /// from it. Measured: 'background: right 20px bottom 10px / 30px 30px …' used to paint the
    /// layer at the position its size had been read into, with the size itself lost.
    /// </summary>
    public static void ParseBackgroundShorthand(string value, ComputedStyle style)
    {
        var expanded = ShorthandExpander.ExpandProperty("background", value);
        // Nothing came out because the value's grammar rejected it, and a declaration the
        // grammar rejects never existed: it resets none of the longhands either.
        if (expanded.Count == 0) return;
        for (int i = 0; i < BackgroundLonghands.Length; i++)
            Apply(style, BackgroundLonghands[i],
                expanded.TryGetValue(BackgroundLonghands[i], out var text) ? text : BackgroundInitials[i]);
    }

    /// <summary>The longhands 'background' owns (CSS Backgrounds 3 §4), in the order they are
    /// applied — the two position axes before the box properties, which do not read them. The
    /// axes are what the shorthand writes, never the pair: 'background-position' is itself a
    /// shorthand of them (§4.1.1.1) and applying the pair here would let a
    /// 'background-position-x' from anywhere in the same block be overwritten by it.</summary>
    private static readonly string[] BackgroundLonghands =
    {
        "background-image", "background-color", "background-repeat", "background-attachment",
        "background-position-x", "background-position-y", "background-size",
        "background-origin", "background-clip",
    };

    /// <summary>The initial value of each of them, which is what the shorthand leaves behind for
    /// a layer it does not describe (CSS 2.1 §14.3).</summary>
    private static readonly string[] BackgroundInitials =
    {
        "none", "transparent", "repeat", "scroll", "0%", "0%", "auto", "padding-box", "border-box",
    };

    /// <summary>
    /// Take the first layer of a comma-separated background longhand. The scalar
    /// position/size/repeat/attachment fields can only hold one, and handing them the
    /// whole list produced a degenerate parse (nothing painted) rather than a
    /// first-layer approximation.
    /// </summary>
    private static string FirstBackgroundLayer(string value)
    {
        if (string.IsNullOrEmpty(value) || value.IndexOf(',') < 0)
            return value;
        var layers = System.Linq.Enumerable.ToArray(SplitCommaOutsideParens(value));
        for (int i = 0; i < layers.Length; i++)
        {
            string layer = layers[i].Trim();
            if (layer.Length > 0)
                return layer;
        }
        return value;
    }

    /// <summary>
    /// Parse a comma-separated background longhand into one entry per layer.
    /// Returns null for a single-value list on purpose: the scalar fields already hold
    /// that value, so one-layer backgrounds (nearly all of them) keep using the exact
    /// same code path and allocate nothing. A property whose single value the scalar cannot
    /// hold — 'background-repeat' keeps two axes — asks for the list whatever its length.
    /// </summary>
    private static List<T>? ParseBackgroundLayerList<T>(string value, Func<string, T> parseOne,
        bool always = false)
    {
        if (string.IsNullOrEmpty(value)) return null;
        var layers = SplitCommaOutsideParens(value).ToArray();
        if (!always && layers.Length < 2 && value.IndexOf(',') < 0) return null;
        List<T>? list = null;
        foreach (var layer in layers)
        {
            string entry = layer.Trim();
            if (entry.Length == 0) continue;
            list ??= new List<T>();
            list.Add(parseOne(entry));
        }
        return list is { Count: > 1 } || always ? list : null;
    }

    private static BackgroundSizeLayer ParseOneBackgroundSize(string value)
    {
        var scratch = new ComputedStyle();
        ParseBackgroundSize(value, scratch);
        return new BackgroundSizeLayer
        {
            Type = scratch.BackgroundSize,
            Width = scratch.BackgroundSizeWidth,
            Height = scratch.BackgroundSizeHeight,
        };
    }

    private static BackgroundRepeatPair ParseOneBackgroundRepeatPair(string value)
    {
        var parts = ShorthandExpander.SplitShorthand(value);
        if (parts.Count >= 2)
            return new BackgroundRepeatPair
            {
                X = ParseBackgroundRepeat(parts[0]),
                Y = ParseBackgroundRepeat(parts[1]),
            };
        // 'repeat-x' and 'repeat-y' name the PAIR they stand for rather than a mode each axis
        // repeats, so a pair kept as (RepeatX, RepeatX) could not be told apart from 'repeat'.
        var single = ParseBackgroundRepeat(value);
        return single switch
        {
            BackgroundRepeat.RepeatX => new BackgroundRepeatPair
            { X = BackgroundRepeat.Repeat, Y = BackgroundRepeat.NoRepeat },
            BackgroundRepeat.RepeatY => new BackgroundRepeatPair
            { X = BackgroundRepeat.NoRepeat, Y = BackgroundRepeat.Repeat },
            _ => new BackgroundRepeatPair { X = single, Y = single },
        };
    }

    /// <summary>The one keyword the scalar field carries for a pair of axes: two axes that agree
    /// collapse to that mode, and the pair 'repeat no-repeat' is what 'repeat-x' means (CSS
    /// Backgrounds 3 §4.1.1); a mixed pair that no single word describes keeps the horizontal
    /// mode, which is the tiling the painter can still act on.</summary>
    private static BackgroundRepeat FoldRepeatPair(BackgroundRepeatPair pair) => (pair.X, pair.Y) switch
    {
        (var x, var y) when x == y => x,
        (BackgroundRepeat.Repeat, BackgroundRepeat.NoRepeat) => BackgroundRepeat.RepeatX,
        (BackgroundRepeat.NoRepeat, BackgroundRepeat.Repeat) => BackgroundRepeat.RepeatY,
        _ => pair.X,
    };

    private static int FindGradientStart(string s)
    {
        string[] funcs = { "linear-gradient", "radial-gradient", "conic-gradient",
                           "repeating-linear-gradient", "repeating-radial-gradient", "repeating-conic-gradient" };
        int best = -1;
        foreach (var f in funcs)
        {
            int idx = s.IndexOf(f + "(", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0 && (best < 0 || idx < best)) best = idx;
        }
        return best;
    }

    private static int FindMatchingParenEnd(string s, int openPos)
    {
        int depth = 0;
        for (int i = openPos; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')') { depth--; if (depth == 0) return i; }
        }
        return -1;
    }

    public static string? ParseUrl(string value)
    {
        if (value.StartsWith("url("))
            return value[4..].Trim(' ', '"', '\'', ')');
        return null;
    }

    /// <summary>Image values that are generated by the engine rather than referenced by url.</summary>
    public static bool IsGeneratedImage(string value)
    {
        var v = value.TrimStart();
        return v.StartsWith("linear-gradient(", StringComparison.OrdinalIgnoreCase)
            || v.StartsWith("repeating-linear-gradient(", StringComparison.OrdinalIgnoreCase)
            || v.StartsWith("radial-gradient(", StringComparison.OrdinalIgnoreCase)
            || v.StartsWith("repeating-radial-gradient(", StringComparison.OrdinalIgnoreCase)
            || v.StartsWith("conic-gradient(", StringComparison.OrdinalIgnoreCase)
            || v.StartsWith("repeating-conic-gradient(", StringComparison.OrdinalIgnoreCase)
            // The rest of the <image> grammar is a function of its own, and a longhand that takes
            // an image keeps the whole thing (measured: 'list-style-image: image-set(url(a.png) 1x)'
            // and 'mask-image: paint(x)' each compute the function back, not 'none').
            || v.StartsWith("image-set(", StringComparison.OrdinalIgnoreCase)
            || v.StartsWith("-webkit-image-set(", StringComparison.OrdinalIgnoreCase)
            || v.StartsWith("paint(", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Normalise an &lt;image&gt; longhand: url(), a generated gradient, or none.</summary>
    public static string? NormalizeImageSource(string value)
    {
        if (IsGeneratedImage(value)) return value.Trim();
        return NormalizeUrlValue(value);
    }

    /// <summary>
    /// Parse a single image value into a URL, or null for 'none' and for an
    /// empty url() (invalid at computed-value time).
    /// </summary>
    public static string? NormalizeUrlValue(string value)
    {
        if (value.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
            return null;
        var url = ParseUrl(value);
        return string.IsNullOrEmpty(url) ? null : url;
    }

    public static void ParseBorderShorthand(string value, ComputedStyle style)
    {
        var parts = ShorthandExpander.SplitShorthand(value);
        bool hasWidth = false;
        bool hasColor = false;
        foreach (var part in parts)
        {
            if (part is "solid" or "dashed" or "dotted" or "double" or "groove" or "ridge"
                or "inset" or "outset" or "none" or "hidden")
            {
                var bs = ParseBorderStyleValue(part);
                style.BorderTopStyle = bs; style.BorderRightStyle = bs;
                style.BorderBottomStyle = bs; style.BorderLeftStyle = bs;
            }
            else if (IsBorderWidthToken(part))
            {
                // thin/medium/thick keywords and any length (px/em/rem) resolve to px.
                var width = BorderWidthPx(part);
                style.BorderTopWidth = width; style.BorderRightWidth = width;
                style.BorderBottomWidth = width; style.BorderLeftWidth = width;
                style.AuthoredWidthSlots |= (uint)CurrentColorSlot.AllBorders;
                hasWidth = true;
            }
            else
            {
                var color = ColorParser.Parse(part, style);
                style.BorderTopColor = color; style.BorderRightColor = color;
                style.BorderBottomColor = color; style.BorderLeftColor = color;
                MarkCurrentColor(style, CurrentColorSlot.AllBorders, part);
                hasColor = true;
            }
        }

        // The border shorthand resets border-width to its initial value (medium) when
        // no width token is present, so 'border: solid' paints a 3px border.
        if (!hasWidth)
        {
            style.BorderTopWidth = style.BorderRightWidth =
                style.BorderBottomWidth = style.BorderLeftWidth = MediumBorderWidth;
            style.AuthoredWidthSlots |= (uint)CurrentColorSlot.AllBorders;
        }

        // The initial border-color is currentcolor, so a shorthand that carries no
        // colour paints the element's text colour rather than a stored black.
        if (!hasColor)
            MarkCurrentColor(style, CurrentColorSlot.AllBorders, "currentcolor");
    }

    /// <summary>A border-width token is one of the keywords or a length the width
    /// parser understands. A leading sign or digit covers the unitless and bare
    /// numbers ('0', '.5', '2px') that 'border: 0' relies on; treating '0' as
    /// neither a width nor a style let the shorthand's medium reset re-inflate it.
    /// A math function is a length as well, so 'border: calc(2px + 1px) solid' is
    /// not mistaken for a colour.</summary>
    internal static bool IsBorderWidthToken(string part) =>
        part.Equals("thin", StringComparison.OrdinalIgnoreCase)
        || part.Equals("medium", StringComparison.OrdinalIgnoreCase)
        || part.Equals("thick", StringComparison.OrdinalIgnoreCase)
        || (part.Length > 0 && (char.IsAsciiDigit(part[0]) || part[0] is '.' or '+' or '-'))
        || IsLengthFunction(part);

    /// <summary>The width slot a per-side border property addresses. The same bit set
    /// records both currentcolour and authored widths because both are per side.</summary>
    private static CurrentColorSlot SideWidthSlot(string side) => side switch
    {
        "top" => CurrentColorSlot.BorderTop,
        "bottom" => CurrentColorSlot.BorderBottom,
        "left" => CurrentColorSlot.BorderLeft,
        _ => CurrentColorSlot.BorderRight,
    };

    private static bool IsLengthFunction(string part)
    {
        int open = part.IndexOf('(');
        if (open <= 0) return false;
        var name = part.AsSpan(0, open);
        return name.Equals("calc", StringComparison.OrdinalIgnoreCase)
            || name.Equals("min", StringComparison.OrdinalIgnoreCase)
            || name.Equals("max", StringComparison.OrdinalIgnoreCase)
            || name.Equals("clamp", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Parses the <c>border-image</c> shorthand. The value is
    /// <c>source slice? / width? / outset? repeat? fill?</c>, where slice has an
    /// optional trailing <c>fill</c>. Only an <c>url(...)</c> source is
    /// supported; other sources (gradients) are stored as nothing so the
    /// painter falls back to the ordinary border. The unresolved parts are kept
    /// as CSS string fragments so the painter's box-value expansion decides the
    /// final pixel semantics for each edge.
    /// </summary>
    public static void ParseBorderImageShorthand(string value, ComputedStyle style)
    {
        style.BorderImageSource = null;
        style.BorderImageSourceText = null;

        var tokens = new List<string>();
        var group = new List<string>();
        int depth = 0;
        foreach (var part in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            group.Add(part);
            depth += part.Count(c => c == '(') - part.Count(c => c == ')');
            if (depth <= 0)
            {
                tokens.Add(string.Join(" ", group));
                group.Clear();
                depth = 0;
            }
        }
        if (group.Count > 0) tokens.Add(string.Join(" ", group));

        var canonical = new List<string>();
        foreach (var token in tokens)
        {
            if (token == "/")
            {
                canonical.Add("/");
            }
            else if (token.Contains('/') && !token.Contains('('))
            {
                var pieces = token.Split('/');
                for (int i = 0; i < pieces.Length; i++)
                {
                    if (pieces[i].Length > 0) canonical.Add(pieces[i]);
                    if (i < pieces.Length - 1) canonical.Add("/");
                }
            }
            else
            {
                canonical.Add(token);
            }
        }

        var slice = new List<string>();
        var width = new List<string>();
        var outset = new List<string>();
        var repeat = new List<string>();
        bool fill = false;
        int boxGroup = 0;
        foreach (var token in canonical)
        {
            if (token == "/") { boxGroup++; continue; }
            var lower = token.ToLowerInvariant();
            if (lower is "stretch" or "repeat" or "round" or "space")
            {
                repeat.Add(lower);
                continue;
            }
            if (lower == "fill") { fill = true; continue; }
            var source = ParseUrl(token);
            if (source != null)
            {
                style.BorderImageSource = source;
                style.BorderImageSourceText = token;
                continue;
            }
            if (IsGeneratedImage(token))
            {
                style.BorderImageSource = token;
                style.BorderImageSourceText = token;
                continue;
            }
            // 'border-image: none' says no image, not a slice named "none": the slice part keeps
            // its initial '100%' (CSS Backgrounds 3 §5.1, measured: 'border-image: none' computes
            // 'border-image-slice: 100%', not 'none'). The same applies to any other reserved word
            // that reaches here without a source — none of them is a slice value.
            if (lower == "none" && style.BorderImageSourceText == null) continue;
            if (boxGroup == 0) slice.Add(token);
            else if (boxGroup == 1) width.Add(token);
            else outset.Add(token);
        }

        style.BorderImageSlice = (slice.Count > 0 ? string.Join(" ", slice) : "100%") + (fill ? " fill" : "");
        // The shorthand resets every part it does not carry, and the width's initial is the
        // number one — not 'auto', which is only one of the values a page may write for it
        // (measured: 'border-image: url(a.png) 3' reads 'url("a.png") 3 / 1 / 0 stretch').
        style.BorderImageWidth = width.Count > 0 ? string.Join(" ", width) : "1";
        style.BorderImageOutset = outset.Count > 0 ? string.Join(" ", outset) : "0";
        style.BorderImageRepeat = repeat.Count > 0 ? string.Join(" ", repeat) : "stretch";
    }

    /// <summary>The keyword 'auto', read as the keyword it is: a CSS keyword is ASCII
    /// case-insensitive, and a property whose initial value is that keyword says so in any case.</summary>
    private static bool IsAutoKeyword(string value)
        => value.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase);

    /// <summary>Records that a color property was declared as the `currentcolor`
    /// keyword; StyleAdjuster substitutes the computed color after inheritance.</summary>
    internal static void MarkCurrentColor(ComputedStyle style, ComputedStyle.CurrentColorSlot slot, string token)
    {
        if (token.Trim().Equals("currentcolor", StringComparison.OrdinalIgnoreCase))
            style.CurrentColorSlots |= (uint)slot;
        else
            style.CurrentColorSlots &= ~(uint)slot;
    }

    private static TextAlignLastType ParseTextAlignLast(string value) => value.Trim().ToLowerInvariant() switch
    {
        "start" => TextAlignLastType.Start,
        "end" => TextAlignLastType.End,
        "left" => TextAlignLastType.Left,
        "right" => TextAlignLastType.Right,
        "center" => TextAlignLastType.Center,
        "justify" => TextAlignLastType.Justify,
        _ => TextAlignLastType.Auto,
    };

    /// <summary>The alignment keywords the six alignment properties share (CSS Box Alignment 3
    /// §4, §6, §7), with the <c>safe</c>/<c>unsafe</c> overflow qualifier a position keyword may
    /// carry. Anything else — a length, a typo — is not a value these properties have, and the
    /// declaration must then be dropped rather than stored as the box's alignment.</summary>
    private static readonly HashSet<string> AlignmentKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "normal", "auto", "stretch", "start", "end", "flex-start", "flex-end", "center",
        // CSS Box Alignment 3 §5: the two edges of the item's own box, words of item and self
        // alignment alone (measured: 'align-items: self-end' and 'justify-self: self-start' stand).
        "self-start", "self-end",
        "left", "right", "baseline", "first baseline", "last baseline",
        "space-between", "space-around", "space-evenly",
        // The legacy family is 'justify-items' alone (CSS Box Alignment 3 §8), and it is written
        // with a space: measured, 'legacy right' stands there while 'legacy-right' and
        // 'align-content: legacy center' both fall.
        "legacy", "legacy left", "legacy right", "legacy center",
        // CSS Anchor Positioning 1 §5: the one anchor spelling self alignment answers.
        "anchor-center",
    };

    /// <summary>The canonical spelling of an alignment value: lower-case, whitespace collapsed,
    /// and null when the token is not an alignment keyword. The property stores this text because
    /// its computed value is the keyword the page used — 'end' answers 'end' and an authored
    /// 'flex-end' answers 'flex-end' (measured), which a single enum could not tell apart.</summary>
    /// <summary>Which words one alignment property answers. The six properties share the keyword
    /// family of CSS Box Alignment 3 §4 and still differ on five of its members, each measured
    /// value by value (snapshots/out/_b294_ref_probeF.txt and _b294_ref_probeG.txt): 'auto' belongs
    /// to self alignment alone, 'left' and 'right' to the content distribution and to
    /// 'justify-items' but not to 'align-*', 'baseline' is nobody's 'justify-content' while
    /// 'last baseline' is not 'align-content''s, 'stretch' is not a content-distribution word in
    /// this engine's table, and the legacy family is the inline axis's own tail.</summary>
    [System.Flags]
    public enum AlignmentWords
    {
        None = 0,
        Auto = 1,
        Side = 2,
        Baseline = 4,
        LastBaseline = 8,
        Stretch = 16,
        Legacy = 32,
        /// <summary>The two self-alignment edges, which the four item and self properties answer
        /// and the two content-distribution properties do not (measured: 'align-items: self-start'
        /// stands while 'place-content: self-start' falls).</summary>
        Self = 64,
        /// <summary>Every word the six properties have between them — the set the helpers fall
        /// back to when a caller does not name a property.</summary>
        Everything = Auto | Side | Baseline | LastBaseline | Stretch | Legacy | Self,
    }

    public const AlignmentWords AlignContentWords = AlignmentWords.Baseline | AlignmentWords.Stretch;
    public const AlignmentWords JustifyContentWords
        = AlignmentWords.Side | AlignmentWords.Stretch;
    public const AlignmentWords AlignItemsWords
        = AlignmentWords.Baseline | AlignmentWords.LastBaseline | AlignmentWords.Stretch
        | AlignmentWords.Self;
    public const AlignmentWords JustifyItemsWords
        = AlignmentWords.Side | AlignmentWords.Baseline | AlignmentWords.LastBaseline
        | AlignmentWords.Stretch | AlignmentWords.Legacy | AlignmentWords.Self;
    public const AlignmentWords AlignSelfWords
        = AlignmentWords.Auto | AlignmentWords.Baseline | AlignmentWords.LastBaseline
        | AlignmentWords.Stretch | AlignmentWords.Self;
    public const AlignmentWords JustifySelfWords
        = AlignmentWords.Auto | AlignmentWords.Side | AlignmentWords.Baseline
        | AlignmentWords.LastBaseline | AlignmentWords.Stretch | AlignmentWords.Self;

    /// <summary>Whether a value is one of the alignment keywords, asked of the same function the
    /// cascade uses so no surface answers twice about one declaration.</summary>
    public static bool IsAlignmentValue(string value,
        AlignmentWords words = AlignmentWords.Everything) =>
        CanonicalAlignmentValue(value, words) != null;

    /// <summary>The canonical spelling of one alignment value, or null when the property asking has
    /// no such word. The grammar of a 'place-*' shorthand needs the spelling itself — not just the
    /// yes or no — because it has to know how many words the first half of the pair took.</summary>
    public static string? CanonicalAlignmentOf(string value, AlignmentWords words) =>
        CanonicalAlignmentValue(value, words);

    private static string? CanonicalAlignmentValue(string value,
        AlignmentWords words = AlignmentWords.Everything)
    {
        // Collapse the runs of space a multi-word keyword may be written with, so that
        // 'first  baseline' and 'first baseline' are the same value.
        var sb = new System.Text.StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (char.IsWhiteSpace(c))
            {
                if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
            }
            else sb.Append(c);
        }
        if (sb.Length > 0 && sb[^1] == ' ') sb.Length--;
        var text = sb.ToString();
        if (text.Length == 0) return null;
        // The qualifier is only legal in front of a position keyword, so it is split off and the
        // remainder checked on its own.
        foreach (var qualifier in new[] { "safe ", "unsafe " })
        {
            if (text.StartsWith(qualifier, StringComparison.OrdinalIgnoreCase))
            {
                var rest = text[qualifier.Length..];
                if (!AlignmentKeywords.Contains(rest) || rest is "normal" or "auto" or "stretch")
                    return null;
                // 'unsafe left' is a position the property has to answer as well as the qualifier
                // does (measured: 'place-content: unsafe start' stands and
                // 'align-items: unsafe left' is no value at all).
                if (!Allows(rest, words)) return null;
                return text.ToLowerInvariant();
            }
        }
        if (!AlignmentKeywords.Contains(text)) return null;
        if (!Allows(text, words)) return null;
        var canonical = text.ToLowerInvariant();
        // 'first' is the baseline the other keyword already names (measured: 'align-items: first
        // baseline' and 'align-content: first baseline' both read back 'baseline').
        if (canonical == "first baseline") canonical = "baseline";
        return canonical;
    }

    /// <summary>Whether one alignment keyword is a word of the property asking. The families the
    /// table holds are the five the six properties divide up between them, and the anchor spelling
    /// belongs to self alignment with 'auto' (all measured).
    private static bool Allows(string keyword, AlignmentWords words)
    {
        var lower = keyword.ToLowerInvariant();
        switch (lower)
        {
            case "auto":
            case "anchor-center":
                return (words & AlignmentWords.Auto) != 0;
            case "left":
            case "right":
                return (words & AlignmentWords.Side) != 0;
            case "baseline":
            case "first baseline":
                return (words & AlignmentWords.Baseline) != 0;
            case "last baseline":
                return (words & AlignmentWords.LastBaseline) != 0;
            case "stretch":
                return (words & AlignmentWords.Stretch) != 0;
            case "self-start":
            case "self-end":
                return (words & AlignmentWords.Self) != 0;
            default:
                if (lower.StartsWith("legacy", StringComparison.Ordinal))
                    return (words & AlignmentWords.Legacy) != 0;
                return true;
        }
    }

    /// <summary>Splits a 'place-*' value into its block and inline side, the inline side
    /// defaulting to the block one (CSS Box Alignment 3 §6). A side that is not an alignment
    /// keyword makes the whole declaration invalid.</summary>
    /// <summary>The text a 'place-*' value reads back as: the two sides in the order the grammar
    /// takes them, with the second left out when it repeats the first, and each side in the
    /// spelling its own longhand uses (measured: 'place-self: center center' and
    /// 'place-content: normal normal' each say one word, 'place-content: first baseline' says
    /// 'baseline start', and 'place-items: center start' says both).</summary>
    public static string PlacePairCanonical(string value, AlignmentWords blockWords,
        AlignmentWords inlineWords)
    {
        var (block, inlineAxis) = PlacePair(value, blockWords, inlineWords);
        return PlacePairText(block, inlineAxis);
    }

    private static (string? block, string? inlineAxis) PlacePair(string value,
        AlignmentWords blockWords = AlignmentWords.Everything,
        AlignmentWords inlineWords = AlignmentWords.Everything)
    {
        var parts = ShorthandExpander.SplitShorthand(value).ToArray();
        if (parts.Length == 0) return (null, null);
        // A side of the pair can itself be two words ('place-items: baseline last baseline'), so
        // the split is decided by what parses rather than by how many spaces there are: the first
        // side is the longest prefix that is a value, and the rest is the second (measured).
        int taken = 1;
        string? block = CanonicalAlignmentValue(parts[0], blockWords);
        if (block == null && parts.Length >= 2)
        {
            block = CanonicalAlignmentValue(parts[0] + " " + parts[1], blockWords);
            taken = 2;
        }
        var rest = parts[taken..];
        var inlineAxis = rest.Length == 0
            ? block
            : CanonicalAlignmentValue(string.Join(" ", rest), inlineWords);
        // A single 'baseline' is a block-axis word the inline axis has no reading for, and the
        // engine answers it with the start edge (measured: 'place-content: baseline' and
        // 'place-content: first baseline' both read back 'baseline start').
        if (rest.Length == 0 && inlineAxis == "baseline"
            && (blockWords & AlignmentWords.Baseline) != 0
            && (inlineWords & AlignmentWords.Baseline) == 0) inlineAxis = "start";
        return block == null || inlineAxis == null ? (null, null) : (block, inlineAxis);
    }

    /// <summary>The text a 'place-*' value reads back as: the two sides, with the second left out
    /// when it repeats the first (measured: 'place-self: center center', 'place-content: normal
    /// normal' and 'place-items: center center' each say one word, while 'center start' says two).
    /// A pair that does not read keeps the text the page wrote, because a printer may not invent a
    /// value the grammar refused.</summary>
    private static string PlacePairText(string? block, string? inlineAxis)
        => block == null || inlineAxis == null ? "normal"
            : inlineAxis == block ? block : block + " " + inlineAxis;

    /// <summary>Writes the two sides of a 'place-*' value onto the pair of longhands it stands
    /// for. Both sides are forwarded as written, because 'normal' means something different to
    /// each of them: it is the initial of the block axis, while the inline axis of 'place-items'
    /// reads it as 'legacy' (CSS Box Alignment 3 §6).</summary>
    private static void ApplyPlace(Action<string> setBlockAxis, Action<string> setInlineAxis,
        string? block, string? inlineAxis)
    {
        if (block == null || inlineAxis == null) return;
        setBlockAxis(block);
        setInlineAxis(inlineAxis);
    }

    public static void ParseBorderSide(ComputedStyle style, string side, string value)
    {
        // A per-side shorthand resets the components it leaves out, so it classifies
        // its tokens exactly like the 'border' shorthand does and writes all three
        // aspects onto the side the property name selected.
        bool hasWidth = false;
        bool hasColor = false;
        foreach (var part in ShorthandExpander.SplitShorthand(value))
        {
            if (part is "solid" or "dashed" or "dotted" or "double" or "groove" or "ridge"
                or "inset" or "outset" or "none" or "hidden")
            {
                var bs = ParseBorderStyleValue(part);
                if (side == "top") style.BorderTopStyle = bs;
                else if (side == "bottom") style.BorderBottomStyle = bs;
                else if (side == "left") style.BorderLeftStyle = bs;
                else style.BorderRightStyle = bs;
            }
            else if (IsBorderWidthToken(part))
            {
                // Any length unit (em, %, calc) and the thin/medium/thick keywords are
                // widths; 'EndsWith("px")' used to drop all but pixel widths.
                var width = BorderWidthPx(part);
                if (side == "top") style.BorderTopWidth = width;
                else if (side == "bottom") style.BorderBottomWidth = width;
                else if (side == "left") style.BorderLeftWidth = width;
                else style.BorderRightWidth = width;
                style.AuthoredWidthSlots |= (uint)SideWidthSlot(side);
                hasWidth = true;
            }
            else
            {
                var color = ColorParser.Parse(part, style);
                var slot = side switch
                {
                    "top" => CurrentColorSlot.BorderTop,
                    "bottom" => CurrentColorSlot.BorderBottom,
                    "left" => CurrentColorSlot.BorderLeft,
                    _ => CurrentColorSlot.BorderRight,
                };
                MarkCurrentColor(style, slot, part);
                if (side == "top") style.BorderTopColor = color;
                else if (side == "bottom") style.BorderBottomColor = color;
                else if (side == "left") style.BorderLeftColor = color;
                else style.BorderRightColor = color;
                hasColor = true;
            }
        }

        if (!hasWidth)
        {
            if (side == "top") style.BorderTopWidth = MediumBorderWidth;
            else if (side == "bottom") style.BorderBottomWidth = MediumBorderWidth;
            else if (side == "left") style.BorderLeftWidth = MediumBorderWidth;
            else style.BorderRightWidth = MediumBorderWidth;
            style.AuthoredWidthSlots |= (uint)SideWidthSlot(side);
        }

        if (!hasColor)
        {
            var resetSlot = side switch
            {
                "top" => CurrentColorSlot.BorderTop,
                "bottom" => CurrentColorSlot.BorderBottom,
                "left" => CurrentColorSlot.BorderLeft,
                _ => CurrentColorSlot.BorderRight,
            };
            MarkCurrentColor(style, resetSlot, "currentcolor");
        }
    }

    /// <summary>
    /// 'border-spacing' takes one or two lengths: the first is the column (inline-axis)
    /// gap, the second - when present - the row (block-axis) gap (CSS 2.1 §17.5).
    /// </summary>
    public static void ApplyBorderSpacing(ComputedStyle style, string value)
    {
        var parts = ShorthandExpander.SplitShorthand(value);
        float inlineSpacing = ParseSize(parts.Count > 0 ? parts[0] : value) ?? 0;
        style.BorderSpacing = Math.Max(0, inlineSpacing);
        style.BorderRowSpacing = parts.Count > 1 ? Math.Max(0, ParseSize(parts[1]) ?? inlineSpacing) : null;
    }

    /// <summary>One half of 'border-spacing' arriving under its legacy longhand name, written on its
    /// own: the column gap or the row gap, leaving the other half as the cascade set it.</summary>
    private static void ApplyBorderAxis(ComputedStyle style, string value, bool row)
    {
        var px = Math.Max(0, ParseSize(value) ?? 0);
        if (row) style.BorderRowSpacing = px;
        else style.BorderSpacing = px;
    }

    public static void ParseBorderWidth(string value, ComputedStyle style)
    {
        var widths = ShorthandExpander.SplitShorthand(value);
        var w = widths.Select(v => v switch
        {
            "thin" => 1f,
            "medium" => 3f,
            "thick" => 5f,
            _ => ParseSize(v) ?? 0
        }).ToList();

        style.BorderTopWidth = w.Count > 0 ? w[0] : 0;
        style.BorderRightWidth = w.Count > 1 ? w[1] : w[0];
        style.BorderBottomWidth = w.Count > 2 ? w[2] : w[0];
        style.BorderLeftWidth = w.Count > 3 ? w[3] : (w.Count > 1 ? w[1] : w[0]);
        style.AuthoredWidthSlots |= (uint)CurrentColorSlot.AllBorders;
    }

    public static void ParseBorderColor(string value, ComputedStyle style)
    {
        var colors = ShorthandExpander.SplitShorthand(value).ToArray();
        var c = colors.Select(v => ColorParser.Parse(v, style)).ToList();
        for (int ci = 0; ci < colors.Length && ci < 4; ci++)
        {
            var slot = ci switch
            {
                0 => CurrentColorSlot.BorderTop,
                1 => CurrentColorSlot.BorderRight,
                2 => CurrentColorSlot.BorderBottom,
                _ => CurrentColorSlot.BorderLeft,
            };
            MarkCurrentColor(style, slot, colors[ci]);
        }
        style.BorderTopColor = c.Count > 0 ? c[0] : SKColors.Black;
        style.BorderRightColor = c.Count > 1 ? c[1] : c[0];
        style.BorderBottomColor = c.Count > 2 ? c[2] : c[0];
        style.BorderLeftColor = c.Count > 3 ? c[3] : (c.Count > 1 ? c[1] : c[0]);
    }

    public static void ParseBorderStyle(string value, ComputedStyle style)
    {
        var styles = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var s = styles.Select(ParseBorderStyleValue).ToList();
        style.BorderTopStyle = s.Count > 0 ? s[0] : BorderStyle.None;
        style.BorderRightStyle = s.Count > 1 ? s[1] : (s.Count > 0 ? s[0] : BorderStyle.None);
        style.BorderBottomStyle = s.Count > 2 ? s[2] : (s.Count > 0 ? s[0] : BorderStyle.None);
        style.BorderLeftStyle = s.Count > 3 ? s[3] : (s.Count > 1 ? s[1] : (s.Count > 0 ? s[0] : BorderStyle.None));
    }

    public static void ParseBorderRadius(string value, ComputedStyle style)
    {
        // 'border-radius: <horizontal-1..4> / <vertical-1..4>' (CSS Backgrounds 3 5.3).
        // A missing vertical half repeats the horizontal one; percentages stay
        // encoded by ParseRadiusValue and resolve against the box at paint time.
        int slash = value.IndexOf('/');
        var horizontal = slash >= 0 ? value[..slash] : value;
        var vertical = slash >= 0 ? value[(slash + 1)..] : horizontal;

        var rx = ToFourRadii(horizontal, style.BorderTopLeftRadius, style.BorderTopRightRadius,
            style.BorderBottomRightRadius, style.BorderBottomLeftRadius);
        var ry = ToFourRadii(vertical, rx[0], rx[1], rx[2], rx[3]);

        style.BorderTopLeftRadius = rx[0];
        style.BorderTopRightRadius = rx[1];
        style.BorderBottomRightRadius = rx[2];
        style.BorderBottomLeftRadius = rx[3];
        style.BorderTopLeftRadiusY = ry[0];
        style.BorderTopRightRadiusY = ry[1];
        style.BorderBottomRightRadiusY = ry[2];
        style.BorderBottomLeftRadiusY = ry[3];
    }

    /// <summary>One corner's curve (CSS Borders 4 §5). The echo table has already validated the
    /// word, so this only maps it to the paint-time enum.</summary>
    private static CornerShape ParseCornerShape(string value) => value.Trim().ToLowerInvariant() switch
    {
        "bevel" => CornerShape.Bevel,
        "scoop" => CornerShape.Scoop,
        "notch" => CornerShape.Notch,
        "square" => CornerShape.Square,
        _ => CornerShape.Round,
    };

    /// <summary>The 'corner-shape' shorthand: one to four shapes expanded to top-left, top-right,
    /// bottom-right, bottom-left following the CSS corner repetition rules.</summary>
    private static void ApplyCornerShapeShorthand(string value, ComputedStyle style)
    {
        var words = Acrux.Core.Css.MaskLayerParser.SplitTopLevel(value, ' ');
        var shapes = new CornerShape[words.Count];
        for (int i = 0; i < words.Count; i++) shapes[i] = ParseCornerShape(words[i]);
        var c = shapes.Length switch
        {
            1 => new[] { shapes[0], shapes[0], shapes[0], shapes[0] },
            2 => new[] { shapes[0], shapes[1], shapes[0], shapes[1] },
            3 => new[] { shapes[0], shapes[1], shapes[2], shapes[1] },
            _ => shapes,
        };
        style.CornerTopLeftShape = c[0];
        style.CornerTopRightShape = c[1];
        style.CornerBottomRightShape = c[2];
        style.CornerBottomLeftShape = c[3];
    }

    /// <summary>Expand a 1-to-4 radius list into top-left, top-right, bottom-right,
    /// bottom-left, following the CSS corner repetition rules.</summary>
    private static float[] ToFourRadii(string value, float tl, float tr, float br, float bl)
    {
        var tokens = ShorthandExpander.SplitShorthand(value);
        var parsed = new List<float>(4);
        foreach (var token in tokens)
            parsed.Add(ParseRadiusValue(token) ?? 0);
        return parsed.Count switch
        {
            0 => new[] { tl, tr, br, bl },
            1 => new[] { parsed[0], parsed[0], parsed[0], parsed[0] },
            2 => new[] { parsed[0], parsed[1], parsed[0], parsed[1] },
            3 => new[] { parsed[0], parsed[1], parsed[2], parsed[1] },
            _ => new[] { parsed[0], parsed[1], parsed[2], parsed[3] },
        };
    }

    public static BorderStyle ParseBorderStyleValue(string value) => value.ToLowerInvariant() switch
    {
        "solid" => BorderStyle.Solid,
        "dashed" => BorderStyle.Dashed,
        "dotted" => BorderStyle.Dotted,
        "double" => BorderStyle.Double,
        "groove" => BorderStyle.Groove,
        "ridge" => BorderStyle.Ridge,
        "inset" => BorderStyle.Inset,
        "outset" => BorderStyle.Outset,
        // 'hidden' is a style of its own, not a spelling of 'none': it wins the collapsing-border
        // comparison and the computed value prints it (CSS 2.1 §8.5.1, measured).
        "hidden" => BorderStyle.Hidden,
        _ => BorderStyle.None
    };

    /// <summary>
    /// Resolve a &lt;length&gt; that a consumer stores in pixels. Every unit the length
    /// parser understands works (calc, viewport, ch/ex/...), and font-relative units
    /// take the element's own font through the ambient FontUnitContext that
    /// <see cref="Apply"/> installs. Percentages are not lengths, so they stay
    /// unresolved and the caller keeps its fallback.
    /// </summary>
    public static float? ParseSize(string value)
    {
        string text = value.Trim();
        if (text.Length == 0) return null;
        if (text.EndsWith('%')) return null;

        if (Length.TryParse(text, out var length) && length != null)
        {
            // 'em' is the element's own font and 'rem' the root's: handing the same number to both
            // roles priced a 'border: 1rem' at the element's font (CSS Values 4 §6.3, measured: a
            // 14px box inside a 16px root gives a 32px border box, not a 28px one).
            var ambient = FontUnitContext.Current;
            float font = ambient?.FontSize ?? 16f;
            float px = length.ToPixels(font, ambient?.RootFontSizeOrInitial ?? 16f, 0, 0);
            if (!float.IsNaN(px)) return px;
        }
        return null;
    }

    /// <summary>Resolve a border-width token: the CSS keywords thin/medium/thick map
    /// to 1/3/5px (CSS Backgrounds 3 §4), otherwise a length via <see cref="ParseSize"/>.
    /// The border shorthand emits per-side width longhands, so this must understand
    /// the keywords, not just lengths.
    /// The result is quantised on the device pixel grid because that is the width both
    /// layout and painting use: 2px at a scale of 1.25 becomes 1.6 CSS px (two device
    /// pixels), while a non-zero width never collapses below one device pixel.</summary>
    public static float BorderWidthPx(string value)
    {
        float width = value.Trim().ToLowerInvariant() switch
        {
            "thin" => 1f,
            "medium" => 3f,
            "thick" => 5f,
            _ => ParseSize(value) ?? 0f,
        };
        return QuantizeToDevices(width);
    }

    /// <summary>'medium' is both a keyword and the border/outline shorthand's initial
    /// width, so the reset paths take the quantised value too.</summary>
    public static float MediumBorderWidth => QuantizeToDevices(3f);

    /// <summary>A width of zero stays zero; anything else takes at least one device
    /// pixel, floored on the grid (Chrome's border computation).</summary>
    private static float QuantizeToDevices(float width)
    {
        if (width <= 0f) return 0f;
        float scale = Fonts.FontMetricsProvider.DeviceScale;
        if (scale <= 0f || float.IsNaN(scale)) return width;
        float device = MathF.Floor(width * scale);
        if (device < 1f) device = 1f;
        return device / scale;
    }

    /// <summary>
    /// Parses one corner radius value, which may be a single length or the
    /// 'horizontal vertical' pair produced for elliptical border-radius.
    /// Uses the horizontal radius (the first value). Percentages are stored
    /// negated (e.g. 50% -> -50): they resolve against the box's own dimensions
    /// at paint time, where every existing consumer's "> 0" guard treats the
    /// unresolved value as unrounded.
    /// </summary>
    public static float? ParseRadiusValue(string value)
    {
        // The pair is 'horizontal vertical'; only a top-level space separates them,
        // so 'calc(10px + 2px)' survives as one token.
        var tokens = ShorthandExpander.SplitShorthand(value.Trim());
        if (tokens.Count == 0) return null;
        string first = tokens[0];
        if (first.EndsWith('%') && first.Length > 1 &&
            float.TryParse(first[..^1], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var pct))
            return -pct;
        return ParseSize(first);
    }

    /// <summary>'border-*-radius: &lt;horizontal&gt; [&lt;vertical&gt;]' for one corner
    /// (0 = top-left, 1 = top-right, 2 = bottom-right, 3 = bottom-left).</summary>
    private static void ApplyRadiusPair(ComputedStyle style, string value, int corner)
    {
        var tokens = ShorthandExpander.SplitShorthand(value).ToArray();
        float horizontal = ParseRadiusValue(tokens.Length > 0 ? tokens[0] : "0") ?? 0;
        // A single value makes the corner circular: the vertical radius mirrors it.
        float vertical = tokens.Length > 1 ? (ParseRadiusValue(tokens[1]) ?? 0) : horizontal;
        switch (corner)
        {
            case 0:
                style.BorderTopLeftRadius = horizontal; style.BorderTopLeftRadiusY = vertical; break;
            case 1:
                style.BorderTopRightRadius = horizontal; style.BorderTopRightRadiusY = vertical; break;
            case 2:
                style.BorderBottomRightRadius = horizontal; style.BorderBottomRightRadiusY = vertical; break;
            default:
                style.BorderBottomLeftRadius = horizontal; style.BorderBottomLeftRadiusY = vertical; break;
        }
    }

    /// <summary>The <c>flex</c> shorthand applied through the one reader the expansion, the echo and
    /// the grammar share, so a count written as a keyword and a count written as two numbers put the
    /// same three values in the style (CSS Flexbox 1 §7.1.1).</summary>
    public static void ParseFlexShorthand(string value, ComputedStyle style)
    {
        if (ShorthandExpander.ParseFlexParts(value) is not { } parts) return;
        ApplyFlexPart("flex-grow", parts.Grow, style);
        ApplyFlexPart("flex-shrink", parts.Shrink, style);
        ApplyFlexPart("flex-basis", parts.Basis, style);
    }

    /// <summary>One part of the <c>flex</c> shorthand, put through the longhand's own parser — an
    /// expression the longhand reads (a <c>calc()</c> factor included) is the same value here as it is
    /// when the page writes that longhand.</summary>
    private static void ApplyFlexPart(string longhand, string part, ComputedStyle style)
    {
        switch (longhand)
        {
            case "flex-grow": if (float.TryParse(part, out var g)) style.FlexGrow = g; break;
            case "flex-shrink": if (float.TryParse(part, out var s)) style.FlexShrink = s; break;
            default: style.FlexBasis = ParseFlexBasis(part); break;
        }
    }

    /// <summary>&lt;'flex-basis'&gt; (CSS Flexbox 1 §7.2): a length, a percentage, <c>auto</c>, and the
    /// <c>content</c> keyword — which measures the item's own content, so layout treats it as the free
    /// space it falls back to while the computed surface answers the word the page wrote (measured:
    /// <c>flex-basis: content</c> computes <c>content</c>). CSS Sizing 4 §2.2 adds the intrinsic
    /// widths and <c>stretch</c> to that set, and <c>stretch</c> is the same case: layout treats it as
    /// the space the item is left with, the computed surface answers the word (measured:
    /// <c>flex-basis: stretch</c> computes <c>stretch</c> and <c>flex: stretch</c> the three parts
    /// <c>1 1 stretch</c>).</summary>
    private static Length ParseFlexBasis(string value)
    {
        var text = value.Trim();
        if (text.Equals("content", StringComparison.OrdinalIgnoreCase))
            return new SizingKeywordLength("content");
        return SizingKeywordLength.For(text) ?? Length.Parse(text);
    }

    public static FlexDirectionType ParseFlexDirection(string value) => value.ToLowerInvariant() switch
    {
        "row-reverse" => FlexDirectionType.RowReverse,
        "column" => FlexDirectionType.Column,
        "column-reverse" => FlexDirectionType.ColumnReverse,
        _ => FlexDirectionType.Row
    };

    public static FlexWrapType ParseFlexWrap(string value) => value.ToLowerInvariant() switch
    {
        "wrap" => FlexWrapType.Wrap,
        "wrap-reverse" => FlexWrapType.WrapReverse,
        _ => FlexWrapType.NoWrap
    };

    public static JustifyContentType ParseJustifyContent(string value) => value.ToLowerInvariant() switch
    {
        "flex-end" or "end" => JustifyContentType.FlexEnd,
        // CSS Box Alignment 3 §5: 'right'/'left' are side values of the content-distribution
        // properties, and on a left-to-right grid 'right' is the end edge.
        "right" => JustifyContentType.FlexEnd,
        "center" => JustifyContentType.Center,
        "space-between" => JustifyContentType.SpaceBetween,
        "space-around" => JustifyContentType.SpaceAround,
        "space-evenly" => JustifyContentType.SpaceEvenly,
        _ => JustifyContentType.FlexStart
    };

    public static AlignItemsType ParseAlignItems(string value) => value.ToLowerInvariant() switch
    {
        // CSS Box Alignment 3 §5: the item's own start and end edges, which in this engine's one
        // writing mode are the same edges 'start' and 'end' name (measured: 'place-items: self-end'
        // puts a grid item on the container's bottom edge).
        "flex-start" or "start" or "left" or "self-start" => AlignItemsType.FlexStart,
        "flex-end" or "end" or "right" or "self-end" => AlignItemsType.FlexEnd,
        "center" => AlignItemsType.Center,
        "baseline" or "first baseline" => AlignItemsType.Baseline,
        _ => AlignItemsType.Stretch
    };

    public static AlignSelfType ParseAlignSelf(string value) => value.ToLowerInvariant() switch
    {
        "flex-start" or "start" or "self-start" => AlignSelfType.FlexStart,
        "flex-end" or "end" or "self-end" => AlignSelfType.FlexEnd,
        "center" => AlignSelfType.Center,
        "baseline" => AlignSelfType.Baseline,
        "stretch" => AlignSelfType.Stretch,
        _ => AlignSelfType.Auto
    };

    /// <summary>'list-style-type' keywords plus the quoted &lt;string&gt; form
    /// (CSS Lists 3 §5, §11).</summary>
    public static ListStyleType ParseListStyleType(string value, ComputedStyle? style = null)
    {
        string text = value.Trim();
        if (text.Length >= 2 && ((text[0] == '"' && text[^1] == '"') || (text[0] == '\'' && text[^1] == '\'')))
        {
            if (style != null)
            {
                style.ListStyleTypeString = text[1..^1];
                style.ListStyleTypeName = null;
            }
            return ListStyleType.String;
        }
        // A keyword form supersedes a string or a custom name the element picked up
        // earlier; the marker generator reads whichever is set, so they have to go.
        if (style != null)
        {
            style.ListStyleTypeString = null;
            style.ListStyleTypeName = null;
        }
        string lower = text.ToLowerInvariant();
        if (MatchListStyleType(lower) is { } preset)
        {
            // The name the page wrote is the computed value's spelling: an alias of a predefined
            // style keeps its own word rather than the canonical one the enum carries
            // (measured: 'list-style-type: upper-alpha' computes 'upper-alpha', 'urdu' computes
            // 'urdu' and 'auto' computes 'auto' — none of them the 'upper-latin', 'persian' or
            // 'disc' the enum would print). The marker generator reads the enum, so the name is
            // only the surface a script sees.
            if (style != null) style.ListStyleTypeName = text;
            return preset;
        }

        // Every other ident names a @counter-style rule (CSS Counter Styles §3.2). The
        // name is kept rather than resolved here: the rule can live in a sheet the
        // cascade has already folded into this value, and an unknown name still has to
        // render as decimal rather than as the initial 'disc'.
        if (style != null && IsCounterStyleName(text))
        {
            style.ListStyleTypeName = text;
            return ListStyleType.Custom;
        }
        // 'auto' is a type of its own (CSS Lists 3 §3.1) and the word the computed value says,
        // even though no counter style by that name exists to resolve (measured).
        if (style != null && lower == "auto")
        {
            style.ListStyleTypeName = text;
            return ListStyleType.Disc;
        }
        return ListStyleType.Disc;
    }

    /// <summary>A &lt;custom-ident&gt; that can name a counter style: an identifier that is
    /// not a CSS-wide keyword and does not collide with a predefined style name.</summary>
    public static bool IsCounterStyleName(string text)
    {
        if (text.Length == 0 || char.IsAsciiDigit(text[0]) || text is "-" or "_")
            return false;
        if (text is "auto" or "inherit" or "initial" or "unset" or "revert" or "none")
            return false;
        foreach (char c in text)
        {
            if (char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '\u00B7' || c > '\u007F')
                continue;
            return false;
        }
        return true;
    }

    /// <summary>The 'list-style-type' keyword table (CSS Lists 3 §5, §A). Null for a
    /// token that is not a type at all, which lets the 'list-style' shorthand tell a
    /// missing part from an unsupported keyword.</summary>
    public static ListStyleType? MatchListStyleType(string keyword) => keyword.ToLowerInvariant() switch
    {
        "disc" => ListStyleType.Disc,
        "circle" => ListStyleType.Circle,
        "square" => ListStyleType.Square,
        "decimal" => ListStyleType.Decimal,
        "decimal-leading-zero" => ListStyleType.DecimalLeadingZero,
        "lower-roman" => ListStyleType.LowerRoman,
        "upper-roman" => ListStyleType.UpperRoman,
        "lower-alpha" or "lower-latin" => ListStyleType.LowerLatin,
        "upper-alpha" or "upper-latin" => ListStyleType.UpperLatin,
        "lower-greek" => ListStyleType.LowerGreek,
        "upper-greek" => ListStyleType.UpperGreek,
        "armenian" or "upper-armenian" => ListStyleType.Armenian,
        "lower-armenian" => ListStyleType.LowerArmenian,
        "georgian" => ListStyleType.Georgian,
        "hebrew" => ListStyleType.Hebrew,
        "ethiopic-numeric" => ListStyleType.EthiopicNumeric,
        "disclosure-open" => ListStyleType.DisclosureOpen,
        "disclosure-closed" => ListStyleType.DisclosureClosed,
        "hiragana" => ListStyleType.Hiragana,
        "katakana" => ListStyleType.Katakana,
        "hiragana-iroha" => ListStyleType.HiraganaIroha,
        "katakana-iroha" => ListStyleType.KatakanaIroha,
        "cjk-decimal" => ListStyleType.CjkDecimal,
        "cjk-ideographic" or "trad-chinese-informal" => ListStyleType.TradChineseInformal,
        "trad-chinese-formal" => ListStyleType.TradChineseFormal,
        "simp-chinese-informal" => ListStyleType.SimpChineseInformal,
        "simp-chinese-formal" => ListStyleType.SimpChineseFormal,
        "japanese-informal" => ListStyleType.JapaneseInformal,
        "japanese-formal" => ListStyleType.JapaneseFormal,
        "korean-hangul-formal" => ListStyleType.KoreanHangulFormal,
        "korean-hanja-informal" => ListStyleType.KoreanHanjaInformal,
        "korean-hanja-formal" => ListStyleType.KoreanHanjaFormal,
        "cjk-earthly-branch" => ListStyleType.CjkEarthlyBranch,
        "cjk-heavenly-stem" => ListStyleType.CjkHeavenlyStem,
        "thai" => ListStyleType.Thai,
        "lao" => ListStyleType.Lao,
        "khmer" or "cambodian" => ListStyleType.Khmer,
        "myanmar" or "burmese" => ListStyleType.Myanmar,
        "mongolian" => ListStyleType.Mongolian,
        "arabic-indic" => ListStyleType.ArabicIndic,
        "persian" or "urdu" => ListStyleType.Persian,
        "devanagari" => ListStyleType.Devanagari,
        "bengali" => ListStyleType.Bengali,
        "tamil" => ListStyleType.Tamil,
        "telugu" => ListStyleType.Telugu,
        "gujarati" => ListStyleType.Gujarati,
        "gurmukhi" => ListStyleType.Gurmukhi,
        "kannada" => ListStyleType.Kannada,
        "malayalam" => ListStyleType.Malayalam,
        "oriya" => ListStyleType.Oriya,
        "tibetan" => ListStyleType.Tibetan,
        "canadian-aboriginal" => ListStyleType.CanadianAboriginal,
        "symbol" => ListStyleType.Symbol,
        "none" => ListStyleType.None,
        _ => null,
    };

    /// <summary>'list-style' is a shorthand for position, image and type
    /// (CSS Lists 3 §4.5); parts it does not carry are reset to their initial value.</summary>
    public static void ParseListStyle(string value, ComputedStyle style)
    {
        var parts = ShorthandExpander.SplitShorthand(value);
        bool sawType = false, sawImage = false, sawPosition = false, saysNoneImage = false;
        style.ListStylePosition = ListStylePosition.Outside;
        style.ListStyleImage = "none";
        // One slot per word, in the order the words arrive — the same reading the grammar uses, and
        // the reason a second position word is a type rather than a redraw of the first
        // (measured: 'list-style: inside outside' computes 'inside none outside').
        foreach (var part in parts)
        {
            var lower = part.ToLowerInvariant();
            if (!sawPosition && lower is "inside" or "outside")
            {
                style.ListStylePosition = lower == "inside"
                    ? ListStylePosition.Inside : ListStylePosition.Outside;
                sawPosition = true;
                continue;
            }
            if (!sawImage && lower.Contains('(') && !lower.StartsWith("calc(", StringComparison.Ordinal))
            {
                style.ListStyleImage = NormalizeImageSource(part) ?? "none";
                sawImage = true;
                continue;
            }
            // 'none' is an image keyword and a marker type of its own: 'list-style: none' computes
            // 'outside none none' (measured), so it claims the image first and a second 'none' then
            // claims the type rather than falling through to the reset that would put 'disc' back.
            if (!sawImage && lower == "none")
            {
                sawImage = true;
                // CSS Lists 3 §3.6: 'none' used as the image is also the type, unless the page
                // named a type of its own (measured: 'list-style: none' computes the pair
                // 'outside none none' while 'list-style: none disc' keeps 'disc').
                saysNoneImage = true;
                continue;
            }
            if (!sawType)
            {
                style.ListStyleType = ParseListStyleType(part, style);
                sawType = true;
            }
        }

        // The shorthand resets every component it does not carry, so 'list-style: inside'
        // computes the marker type back to its initial 'disc' and forgets a custom string — except
        // after a 'none' image, which says the type too (CSS Lists 3 §3.6, measured).
        if (!sawType)
        {
            style.ListStyleType = saysNoneImage ? ListStyleType.None : ListStyleType.Disc;
            style.ListStyleTypeString = null;
            style.ListStyleTypeName = saysNoneImage ? "none" : null;
        }
    }

    /// <summary>'text-overflow' accepts the two keywords plus a &lt;string&gt; that replaces
    /// the ellipsis (CSS UI 4 &#167;4.4). The two-value form addresses the block axis with
    /// its second value, which this engine does not clip separately, so the first value
    /// wins. 'no-ellipsis' asks for plain clipping.</summary>
    public static void ParseTextOverflow(string value, ComputedStyle style)
    {
        style.TextOverflowString = null;
        style.TextOverflow = TextOverflowType.Clip;

        string text = value.Trim();
        if (text.Length == 0) return;

        if (text[0] == '"' || text[0] == '\'')
        {
            int close = IndexOfClosingQuote(text, text[0]);
            if (close < 0) return;
            string marker = UnescapeCssString(text[1..close]);
            if (marker.Length == 0)
                return; // An empty replacement asks for plain clipping.
            style.TextOverflowString = marker;
            style.TextOverflow = TextOverflowType.Ellipsis;
            return;
        }

        string[] parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 0 && parts[0].Equals("ellipsis", StringComparison.OrdinalIgnoreCase))
            style.TextOverflow = TextOverflowType.Ellipsis;
        // 'clip' and 'no-ellipsis' both clip without a marker.
    }

    private static int IndexOfClosingQuote(string text, char quote)
    {
        for (int i = 1; i < text.Length; i++)
        {
            if (text[i] == '\\') i++;
            else if (text[i] == quote) return i;
        }
        return -1;
    }

    /// <summary>Resolve the escapes a quoted CSS &lt;string&gt; may carry: a backslash
    /// before a literal character, and up to six hex digits for a codepoint optionally
    /// followed by one whitespace character that belongs to the escape rather than to the
    /// text (CSS Syntax 3 §4.3.8). Measured: <c>"\2014 a"</c> is the two characters '—a' and
    /// <c>"\0041 B"</c> is 'AB', so the space after four, five or six digits is consumed all the
    /// same — and the character that stopped the digits is not, because a page that wrote
    /// <c>"\2014-x"</c> meant the dash.</summary>
    internal static string UnescapeCssString(string text)
    {
        if (text.IndexOf('\\') < 0) return text;
        var outText = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c != '\\' || i + 1 >= text.Length)
            {
                outText.Append(c);
                i++;
                continue;
            }
            i++;
            char next = text[i];
            if (!IsHexDigit(next))
            {
                // A backslash in front of a character that is not a hex digit is that character:
                // '\n' is the letter 'n', not a line feed (CSS Syntax 3 §4.3.8, measured:
                // 'hyphenate-character: "\n"' reads back '"n"').
                outText.Append(next);
                i++;
                continue;
            }
            int code = 0, taken = 0;
            while (i < text.Length && taken < 6 && IsHexDigit(text[i]))
            {
                code = code * 16 + HexValue(text[i]);
                i++;
                taken++;
            }
            // One whitespace character after the digits ends the escape and is not content; the
            // character that stopped the digits is left for the next turn of the loop to append.
            if (i < text.Length && (text[i] == ' ' || text[i] == '\t' || text[i] == '\n'
                    || text[i] == '\r' || text[i] == '\f')) i++;
            if (code is > 0 and <= 0x10FFFF)
                outText.Append(char.ConvertFromUtf32(code));
        }
        return outText.ToString();
    }

    private static bool IsHexDigit(char c) =>
        (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

    private static int HexValue(char c) =>
        c <= '9' ? c - '0' : char.ToLowerInvariant(c) - 'a' + 10;

    private static bool IsQuotedString(string text)
    {
        string trimmed = text.Trim();
        return trimmed.Length >= 2 && ((trimmed[0] == '"' && trimmed[^1] == '"')
            || (trimmed[0] == '\'' && trimmed[^1] == '\''));
    }

    /// <summary>Apply a 'font' shorthand. The reading is done once, by
    /// <see cref="ShorthandExpander.ParseFontShorthand"/>, so the grammar, the CSSOM echo and these
    /// longhands cannot disagree about what the page wrote (CSS Fonts 4 §5.2/§5.3).</summary>
    public static void ParseFontShorthand(string value, ComputedStyle style)
    {
        // CSS Fonts 4 §5.3: the shorthand resets the variant slots it does not
        // carry, otherwise a previous font-variant(-caps) would leak through.
        style.FontVariant = "normal";
        style.FontVariantCaps = "normal";
        style.FontStretch = "normal";
        var parts = ShorthandExpander.ParseFontShorthand(value);
        if (parts == null) return;

        if (parts.SystemFont != null)
        {
            // A system-font keyword stands for the platform's own face and size (measured: all six
            // answer 16px Arial here), and it says nothing about the other slots.
            var system = ShorthandExpander.SystemFontFace();
            SetFontSize(style, system.Size, Length.ParseFontSize(system.Size, style.FontSize));
            style.FontFamily = ParseFontFamily(system.Family);
            return;
        }

        if (parts.Style is { } fontStyle)
        {
            if (fontStyle == "italic") style.FontStyle = FontStyleType.Italic;
            else if (fontStyle.StartsWith("oblique", StringComparison.Ordinal))
            {
                // 'oblique 40deg' keeps its angle, which is what the computed surface prints
                // (CSS Fonts 4 §3.2; measured for b225 §D and again for 'font:' here).
                style.FontStyle = FontStyleType.Oblique;
                var angle = fontStyle["oblique".Length..].Trim();
                if (angle.Length > 0 && Acrux.Core.Dom.Animations.CssValueTokenizer.TrySplitUnit(angle, out var degrees, out _))
                    style.FontStyleObliqueDegrees = (float)degrees;
            }
        }
        if (parts.Variant != null)
        {
            style.FontVariant = parts.Variant;
            style.FontVariantCaps = parts.Variant;
        }
        if (parts.Weight != null) ApplyFontWeight(style, parts.Weight);
        if (parts.Stretch != null) style.FontStretch = parts.Stretch;
        SetFontSize(style, parts.Size, Length.ParseFontSize(parts.Size, style.FontSize));
        if (parts.LineHeight != null
            && !parts.LineHeight.Equals("normal", StringComparison.OrdinalIgnoreCase))
            Fonts.LineBoxMetrics.ApplyLineHeight(style, parts.LineHeight);
        style.FontFamily = ParseFontFamily(parts.Family);
    }

    public static void ParseOutlineShorthand(string value, ComputedStyle style)
    {
        bool hasWidth = false;
        bool hasStyle = false;
        foreach (var part in ShorthandExpander.SplitShorthand(value))
        {
            if (part is "solid" or "dashed" or "dotted" or "double" or "groove" or "ridge"
                or "inset" or "outset" or "none" or "hidden")
            {
                style.OutlineStyle = ParseBorderStyleValue(part);
                style.OutlineStyleIsAuto = false;
                hasStyle = true;
            }
            else if (part.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                style.OutlineStyleIsAuto = true;
                hasStyle = true;
            }
            else if (IsBorderWidthToken(part))
            {
                // Keywords, any length unit and calc() are all widths.
                style.OutlineWidth = BorderWidthPx(part);
                style.AuthoredWidthSlots |= (uint)CurrentColorSlot.Outline;
                hasWidth = true;
            }
            else
            {
                style.OutlineColor = ColorParser.Parse(part, style);
                MarkCurrentColor(style, CurrentColorSlot.Outline, part);
            }
        }

        // 'outline' resets the components it does not carry: width back to medium and
        // style back to none (CSS UI 4 §5), so 'outline: 3px' draws nothing.
        if (!hasWidth)
        {
            style.OutlineWidth = MediumBorderWidth;
            style.AuthoredWidthSlots |= (uint)CurrentColorSlot.Outline;
        }
        if (!hasStyle) style.OutlineStyle = BorderStyle.None;
    }

    public static void ParseShorthand2(string value, out Length a, out Length b)
    {
        var parts = ShorthandExpander.SplitShorthand(value).ToArray();
        a = Length.Parse(parts.Length > 0 ? parts[0] : "0");
        b = Length.Parse(parts.Length > 1 ? parts[1] : parts[0]);
    }

    public static Length? ParsePositionKeywordOrLength(string value)
    {
        // The edge keywords are the percentages they lay out as (CSS Backgrounds 3 §4.1.1), not
        // pixel offsets: 'left' reads back as '0%' on the computed surface (measured), and a pixel
        // zero would print as '0px' instead.
        return value.ToLowerInvariant() switch
        {
            "left" or "top" => new PercentLength(0),
            "center" => new PercentLength(0.5f),
            "right" or "bottom" => new PercentLength(1),
            _ => Length.TryParse(value, out var l) ? l : null
        };
    }

    public static void ParsePosition(string value, out Length? x, out Length? y)
    {
        var parts = ShorthandExpander.SplitShorthand(value).ToArray();
        x = parts.Length > 0 ? ParsePositionKeywordOrLength(parts[0]) : null;
        y = parts.Length > 1 ? ParsePositionKeywordOrLength(parts[1]) : null;
    }

    public static void ParseInsetShorthand(string value, ComputedStyle style)
    {
        var parts = ShorthandExpander.SplitShorthand(value).ToArray();
        if (parts.Length == 0) return;
        style.Top = Length.Parse(parts[0]);
        style.Right = Length.Parse(parts.Length > 1 ? parts[1] : parts[0]);
        style.Bottom = Length.Parse(parts.Length > 2 ? parts[2] : parts[0]);
        style.Left = Length.Parse(parts.Length > 3 ? parts[3] : (parts.Length > 1 ? parts[1] : parts[0]));
    }

    /// <summary>The logical box properties whose physical target depends on
    /// 'direction' (CSS Logical Properties 1 §2). They are applied immediately (so a
    /// style that never reaches the adjuster still gets the LTR answer) and queued for
    /// a second pass once 'direction' is final. The physical longhands they alias are
    /// deliberately not queued: they need no re-mapping, and the cascade resolves each
    /// property id independently (StyleCascade.ApplyIfPresent → TryGetWinner) before
    /// walking ids in enum order, so authoring order between an alias pair is already
    /// lost by the time Apply runs — queueing the physical side could not restore it
    /// (residual gap #205).</summary>
    private static readonly System.Collections.Generic.HashSet<string> BoxEdgeProperties =
        new(System.StringComparer.OrdinalIgnoreCase)
        {
            "margin-inline", "margin-inline-start", "margin-inline-end",
            "padding-inline", "padding-inline-start", "padding-inline-end",
            "border-inline", "border-inline-start", "border-inline-end",
            "border-inline-width", "border-inline-style", "border-inline-color",
            "border-inline-start-width", "border-inline-start-style", "border-inline-start-color",
            "border-inline-end-width", "border-inline-end-style", "border-inline-end-color",
            "inset-inline", "inset-inline-start", "inset-inline-end",
            "scroll-margin-inline", "scroll-margin-inline-start", "scroll-margin-inline-end",
            "scroll-padding-inline", "scroll-padding-inline-start", "scroll-padding-inline-end",
            "border-start-start-radius", "border-start-end-radius",
            "border-end-start-radius", "border-end-end-radius",
        };

    /// <summary>'orphans' / 'widows' take an &lt;integer&gt; of at least 1; a decimal or a
    /// value below 1 is out of range, so the caller keeps the inherited value.</summary>
    private static bool TryFragmentationCount(string value, out int result)
    {
        result = 0;
        string v = value.Trim();
        if (!int.TryParse(v, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var n))
            return false;
        if (n < 1) return false;
        result = n;
        return true;
    }

    private static bool IsLogicalBoxProperty(string name) => BoxEdgeProperties.Contains(name);

    private static void QueueLogicalProperty(ComputedStyle style, string name, string value)
    {
        var list = style.PendingBoxEdgeProperties ??= new();
        string lower = name.ToLowerInvariant();
        for (int i = list.Count - 1; i >= 0; i--)
        {
            // One entry per property name, the last-authored value winning.
            if (list[i].Key.Equals(lower, StringComparison.OrdinalIgnoreCase))
                list.RemoveAt(i);
        }
        list.Add(new System.Collections.Generic.KeyValuePair<string, string>(lower, value));
    }

    /// <summary>Physical side of the inline-start edge: 'direction: rtl' puts it on
    /// the right (CSS Logical Properties 1 §2). 'writing-mode' is not supported yet
    /// (gap #131), so the block axis keeps its physical top/bottom mapping.</summary>
    /// <summary>Physical corner index for a logical corner name. Corners are numbered
    /// 0=top-left, 1=top-right, 2=bottom-right, 3=bottom-left; 'direction: rtl' swaps
    /// the inline pair. The block axis keeps its physical meaning because 'writing-mode'
    /// is not supported yet (gap #131).</summary>
    private static int LogicalCorner(ComputedStyle style, int ltrCorner, int rtlCorner) =>
        style.Direction == "rtl" ? rtlCorner : ltrCorner;

    // The inline axis runs along the reading direction: left/right in a horizontal writing
    // mode, top/bottom in a vertical one (CSS Writing Modes 4 §2, measured: 'writing-mode:
    // vertical-rl; margin-inline: 10px' sets margin-top/bottom to 10px, where a direction-only
    // read left them at 0px). The block axis is the perpendicular one.
    private static bool IsVerticalWriting(ComputedStyle style) =>
        style.WritingMode is WritingModeType.VerticalRl or WritingModeType.VerticalLr;

    private static string InlineStartSide(ComputedStyle style)
    {
        if (IsVerticalWriting(style)) return "top";
        return style.Direction == "rtl" ? "right" : "left";
    }

    private static string InlineEndSide(ComputedStyle style)
    {
        if (IsVerticalWriting(style)) return "bottom";
        return style.Direction == "rtl" ? "left" : "right";
    }

    /// <summary>Set one margin side by physical name.</summary>
    private static void SetMarginSide(ComputedStyle style, string side, Length value)
    {
        switch (side)
        {
            case "top": style.MarginTop = value; break;
            case "bottom": style.MarginBottom = value; break;
            case "left": style.MarginLeft = value; break;
            default: style.MarginRight = value; break;
        }
    }

    private static void SetPaddingSide(ComputedStyle style, string side, Length value)
    {
        switch (side)
        {
            case "top": style.PaddingTop = value; break;
            case "bottom": style.PaddingBottom = value; break;
            case "left": style.PaddingLeft = value; break;
            default: style.PaddingRight = value; break;
        }
    }

    /// <summary>One border width on one physical side, mirroring the
    /// 'border-&lt;side&gt;-width' longhand (the authored slot is recorded so
    /// 'ApplyInitialBorderWidths' can turn a style without a width into 'medium').</summary>
    private static void SetBorderWidthSide(ComputedStyle style, string side, string value)
    {
        var w = BorderWidthPx(value);
        switch (side)
        {
            case "top": style.BorderTopWidth = w; break;
            case "bottom": style.BorderBottomWidth = w; break;
            case "left": style.BorderLeftWidth = w; break;
            default: style.BorderRightWidth = w; break;
        }
        style.AuthoredWidthSlots |= (uint)SideWidthSlot(side);
    }

    private static void SetBorderStyleSide(ComputedStyle style, string side, string value)
    {
        var bs = ParseBorderStyleValue(value);
        switch (side)
        {
            case "top": style.BorderTopStyle = bs; break;
            case "bottom": style.BorderBottomStyle = bs; break;
            case "left": style.BorderLeftStyle = bs; break;
            default: style.BorderRightStyle = bs; break;
        }
    }

    private static void SetBorderColorSide(ComputedStyle style, string side, string value)
    {
        var color = ColorParser.Parse(value, style);
        var slot = SideWidthSlot(side);
        MarkCurrentColor(style, slot, value);
        switch (side)
        {
            case "top": style.BorderTopColor = color; break;
            case "bottom": style.BorderBottomColor = color; break;
            case "left": style.BorderLeftColor = color; break;
            default: style.BorderRightColor = color; break;
        }
    }

    /// <summary>Every logical pair shorthand's value list, read the same way (CSS Logical
    /// Properties 1 §4): one value says both edges, two put the first on the start edge and the
    /// second on the end one. Measured across all six: 'border-inline-color: red blue' computes
    /// 'rgb(255, 0, 0) rgb(0, 0, 255)', 'border-inline-style: dotted dashed' computes
    /// 'dotted dashed', and one word still says both.</summary>
    private static void SetBorderPairSides(ComputedStyle style,
        Action<ComputedStyle, string, string> setSide, string startSide, string endSide,
        string value)
    {
        var parts = ShorthandExpander.SplitShorthand(value);
        if (parts.Count == 0) return;
        setSide(style, startSide, parts[0]);
        setSide(style, endSide, parts.Count > 1 ? parts[1] : parts[0]);
    }

    /// <summary>
    /// Maps inline-axis insets (from inset-inline[-start|-end]) onto the
    /// physical left/right properties. With 'direction: rtl' the start and end
    /// edges flip (CSS Logical 1 §4.3). A null argument means "not specified".
    /// </summary>
    private static void ApplyInlineInset(ComputedStyle style, Length? start, Length? end)
    {
        bool rtl = style.Direction == "rtl";
        if (start != null)
        {
            if (rtl) style.Right = start; else style.Left = start;
        }
        if (end != null)
        {
            if (rtl) style.Left = end; else style.Right = end;
        }
    }

    /// <summary>'text-decoration-line' takes a space-separated list of keywords
    /// (CSS Text Decoration 4 §2.1), so 'underline overline' asks for two lines.</summary>
    public static TextDecorationLineType ParseTextDecorationLine(string value)
    {
        var result = TextDecorationLineType.None;
        foreach (var token in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            switch (token.ToLowerInvariant())
            {
                case "none": return TextDecorationLineType.None;
                case "underline": result |= TextDecorationLineType.Underline; break;
                case "overline": result |= TextDecorationLineType.Overline; break;
                case "line-through": result |= TextDecorationLineType.LineThrough; break;
                case "blink": result |= TextDecorationLineType.Blink; break;
                case "spelling-error": result |= TextDecorationLineType.SpellingError; break;
                case "grammar-error": result |= TextDecorationLineType.GrammarError; break;
            }
        }
        return result;
    }

    /// <summary>The engine keeps a pre-flags copy of the line list in the legacy
    /// 'text-decoration' enum; it can only name one line, so it follows the first
    /// one the modern property asks for.</summary>
    public static TextDecorationType LegacyTextDecorationOf(TextDecorationLineType line) =>
        line.HasUnderline() ? TextDecorationType.Underline
        : line.HasOverline() ? TextDecorationType.Overline
        : line.HasLineThrough() ? TextDecorationType.LineThrough
        : TextDecorationType.None;

    public static TextDecorationStyleType ParseTextDecorationStyle(string value) => value.ToLowerInvariant() switch
    {
        "double" => TextDecorationStyleType.Double,
        "dotted" => TextDecorationStyleType.Dotted,
        "dashed" => TextDecorationStyleType.Dashed,
        "wavy" => TextDecorationStyleType.Wavy,
        _ => TextDecorationStyleType.Solid
    };

    /// <summary>'text-decoration-thickness: auto | from-font | &lt;length&gt; | &lt;percentage&gt;'
    /// (CSS Text Decoration 4 §3.4). Percentages resolve against the font size.</summary>
    private static void ApplyTextDecorationThickness(ComputedStyle style, string value)
    {
        var token = value.Trim().ToLowerInvariant();
        if (token == "from-font")
        {
            style.TextDecorationThicknessFromFont = true;
            style.TextDecorationThickness = float.NaN;
            style.TextDecorationThicknessPercent = 0;
            return;
        }
        style.TextDecorationThicknessFromFont = false;
        if (token == "auto" || !Length.TryParse(token, out var length))
        {
            style.TextDecorationThickness = float.NaN;
            style.TextDecorationThicknessPercent = 0;
            return;
        }
        // A percentage is priced against the font for the painter but kept as the percentage it
        // was for the computed value, which the reference engine does not resolve (measured).
        style.TextDecorationThicknessPercent =
            length is PercentLength thicknessPercent ? thicknessPercent.Value * 100f : 0;
        // A negative thickness is kept as the page wrote it — the reference engine answers
        // 'text-decoration-thickness: -2px' with '-2px' (measured) — and the painter, which cannot
        // draw a stripe thinner than nothing, clamps it to its own minimum.
        style.TextDecorationThickness =
            length.ToPixels(style.FontSize, style.RootFontSizeOrInitial, 0, 0);
    }

    /// <summary>'text-decoration-color: auto | &lt;color&gt;' (CSS Text Decoration 4
    /// §3.2). 'auto' is a distinct state, not a color: it paints with the element's
    /// own 'color', while an authored 'transparent' is explicit ink that must draw
    /// nothing — keying that distinction on the alpha channel conflated the two and
    /// made every zero-alpha spelling paint the text color.</summary>
    private static void ApplyTextDecorationColor(ComputedStyle style, string value)
    {
        var token = value.Trim();
        if (token.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            style.TextDecorationColorIsAuto = true;
            style.TextDecorationColor = default;
            // Clear any stale currentColor slot: 'auto' is resolved at use time, and
            // leaving the slot set would re-make the color explicit in the adjuster.
            MarkCurrentColor(style, CurrentColorSlot.TextDecoration, token);
            return;
        }
        style.TextDecorationColorIsAuto = false;
        style.TextDecorationColor = ColorParser.Parse(token, style);
        MarkCurrentColor(style, CurrentColorSlot.TextDecoration, token);
    }

    /// <summary>'text-underline-offset: auto | &lt;length&gt; | &lt;percentage&gt;'
    /// (CSS Text Decoration 4 §3.2); percentages resolve against the font size.</summary>
    /// <summary>The percentage of a length-percentage token, in percent units ('50%' gives 50), or
    /// zero when the value carried no percentage. The spacing properties and the underline offset all
    /// keep an authored percentage on the computed surface (measured, each), so they all read it the
    /// same way.</summary>
    private static float PercentOf(string token) =>
        Acrux.Core.Dom.Animations.CssValueTokenizer.TrySplitUnit(token.Trim(), out var number, out var unit)
        && unit == "%" ? (float)number : 0f;

    private static void ApplyTextUnderlineOffset(ComputedStyle style, string value)
    {
        var token = value.Trim().ToLowerInvariant();
        if (token == "auto" || !Length.TryParse(token, out var length))
        {
            style.TextUnderlineOffsetIsAuto = true;
            style.TextUnderlineOffset = 0;
            return;
        }
        style.TextUnderlineOffsetIsAuto = false;
        // A percentage is priced at used-value time, so the computed surface keeps the percentage the
        // page wrote (measured: 'text-underline-offset: 50%' computes '50%'), while the field the
        // painter reads still carries the font-relative pixels.
        style.TextUnderlineOffsetPercent =
            Acrux.Core.Dom.Animations.CssValueTokenizer.TrySplitUnit(token, out var percent, out var unit)
            && unit == "%" ? (float)percent : 0f;
        style.TextUnderlineOffset = length.ToPixels(style.FontSize, style.RootFontSizeOrInitial, 0, 0);
    }

    /// <summary>'text-underline-position: auto | from-font | alphabetic | under | left | right'.</summary>
    private static TextUnderlinePositionType ParseTextUnderlinePosition(string value)
        => TryParseTextUnderlinePosition(value, out var result) ? result : TextUnderlinePositionType.Auto;

    /// <summary>'text-underline-position' = a vertical choice (auto | under | from-font) and an
    /// optional horizontal one (left | right). 'alphabetic' is refused (measured: the reference
    /// engine drops it), 'auto' does not pair with a horizontal edge, and no kind may repeat. The
    /// computed value prints the vertical first, so 'left under' reads back 'under left'.</summary>
    public static bool TryParseTextUnderlinePosition(string value, out TextUnderlinePositionType result)
    {
        result = 0;
        int vertical = 0, horizontal = 0;
        foreach (var token in (value ?? string.Empty).Trim()
                     .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            int bit = token.ToLowerInvariant() switch
            {
                "auto" => (int)TextUnderlinePositionType.Auto,
                "under" => (int)TextUnderlinePositionType.Under,
                "from-font" => (int)TextUnderlinePositionType.FromFont,
                "left" => (int)TextUnderlinePositionType.Left,
                "right" => (int)TextUnderlinePositionType.Right,
                _ => 0,
            };
            if (bit == 0) return false;
            if (bit <= (int)TextUnderlinePositionType.FromFont)
            {
                if (vertical != 0) return false;
                vertical = bit;
            }
            else
            {
                if (horizontal != 0) return false;
                horizontal = bit;
            }
        }
        if (vertical == 0 && horizontal == 0) return false;
        if (vertical == (int)TextUnderlinePositionType.Auto && horizontal != 0) return false;
        result = (TextUnderlinePositionType)(vertical | horizontal);
        return true;
    }

    /// <summary>'text-decoration' = &lt;line&gt;* || &lt;style&gt; || &lt;color&gt; || &lt;thickness&gt;.
    /// Tokens are classified rather than consumed positionally, and any longhand the
    /// shorthand leaves out returns to its initial value.</summary>
    public static void ParseTextDecorationShorthand(string value, ComputedStyle style)
    {
        style.TextDecorationLine = TextDecorationLineType.None;
        style.TextDecorationStyle = TextDecorationStyleType.Solid;
        style.TextDecorationColor = default;
        style.TextDecorationColorIsAuto = true;
        style.TextDecorationThickness = float.NaN;
        style.TextDecorationThicknessFromFont = false;

        foreach (var part in ShorthandExpander.SplitShorthand(value))
        {
            var lower = part.ToLowerInvariant();
            switch (lower)
            {
                case "none":
                    style.TextDecoration = TextDecorationType.None;
                    return;
                case "underline":
                    style.TextDecorationLine |= TextDecorationLineType.Underline;
                    continue;
                case "overline":
                    style.TextDecorationLine |= TextDecorationLineType.Overline;
                    continue;
                case "line-through":
                    style.TextDecorationLine |= TextDecorationLineType.LineThrough;
                    continue;
                // 'blink' is a line the reference engine still stores and still does not blink,
                // and the two error lines are lines too (measured: 'text-decoration: blink dotted'
                // reads 'blink dotted', and the legacy single-line enum names none of them, so
                // nothing is drawn).
                case "blink":
                    style.TextDecorationLine |= TextDecorationLineType.Blink;
                    continue;
                case "spelling-error":
                    style.TextDecorationLine |= TextDecorationLineType.SpellingError;
                    continue;
                case "grammar-error":
                    style.TextDecorationLine |= TextDecorationLineType.GrammarError;
                    continue;
                case "solid":
                case "double":
                case "dotted":
                case "dashed":
                case "wavy":
                    style.TextDecorationStyle = ParseTextDecorationStyle(lower);
                    continue;
                case "auto":
                case "from-font":
                    ApplyTextDecorationThickness(style, lower);
                    continue;
            }
            if (Length.TryParse(lower, out _))
            {
                ApplyTextDecorationThickness(style, lower);
                continue;
            }
            ApplyTextDecorationColor(style, part);
        }
        style.TextDecoration = LegacyTextDecorationOf(style.TextDecorationLine);
    }

    /// <summary>'text-shadow' is none | &lt;shadow&gt;# with
    /// <c>[ &lt;color&gt;? &amp;&amp; &lt;length&gt;{2,3} ]</c> (CSS Text Decoration 4 §4.1). Each
    /// comma-separated shadow is classified on its own, so a colour may lead or trail the two
    /// or three lengths and a list of shadows keeps all of its members.</summary>
    public static List<TextShadowValue> ParseTextShadow(string value)
    {
        var shadows = new List<TextShadowValue>();
        if (string.IsNullOrEmpty(value) || value.Trim() == "none") return shadows;

        foreach (var component in SplitCommaOutsideParens(value))
        {
            var parts = ShorthandExpander.SplitShorthand(component.Trim()).ToArray();
            var lengths = new List<float>(3);
            var color = new List<string>(4);
            foreach (var raw in parts)
            {
                var token = raw.Trim();
                if (!ColorParser.LooksLikeColor(token) && ParseSize(token) is float px)
                {
                    if (lengths.Count < 3) lengths.Add(px);
                    continue;
                }
                color.Add(token);
            }
            if (lengths.Count is < 2 or > 3 || color.Count > 1) continue;
            // A shadow with no colour is painted with the text's own colour, and the computed value
            // says so (measured: 'text-shadow: 1px 2px' on a page whose colour is rgb(9,9,9) reads
            // 'rgb(9, 9, 9) 1px 2px 0px'). 'currentcolor' written out is the same value and is
            // resolved the same way.
            var shadowColor = color.Count > 0
                ? ColorParser.Parse(string.Join(" ", color))
                : new SKColor(0, 0, 0, 255);
            shadows.Add(new TextShadowValue(shadowColor, lengths[0], lengths[1],
                lengths.Count > 2 ? lengths[2] : 0f,
                ColorIsCurrentColor: color.Count == 0
                    || string.Join(" ", color).Equals("currentcolor", StringComparison.OrdinalIgnoreCase)));
        }
        return shadows;
    }

    public static ObjectFitType ParseObjectFit(string value) => value.ToLowerInvariant() switch
    {
        "contain" => ObjectFitType.Contain,
        "cover" => ObjectFitType.Cover,
        "none" => ObjectFitType.None,
        "scale-down" => ObjectFitType.ScaleDown,
        _ => ObjectFitType.Fill
    };

    /// <summary>CSS Text 3 §3.4: a unitless 'tab-size' counts space advances of the
    /// element's primary font; a length value is used as-is.</summary>
    private static void ParseColumns(ComputedStyle style, string value)
    {
        // columns: <column-width> || <column-count>. Each component takes at most
        // one token, so a second length ("92px 8px") or a second integer is a
        // syntax error and the whole declaration is dropped: the longhands keep
        // whatever an earlier cascade origin gave them. Parsing into locals first
        // is what makes that possible - writing as we go would already have reset
        // the pair by the time the bad token shows up.
        int count = 0;
        Length? width = null;
        bool hasCount = false;
        bool hasWidth = false;
        foreach (var token in ShorthandExpander.SplitShorthand(value))
        {
            string part = token.Trim();
            if (part.Length == 0)
                continue;
            if (part.Equals("auto", StringComparison.OrdinalIgnoreCase))
                continue;
            if (int.TryParse(part, out int parsed))
            {
                if (hasCount || parsed <= 0)
                    return;
                hasCount = true;
                count = parsed;
                continue;
            }
            var length = Length.Parse(part);
            if (hasWidth || length == null)
                return;
            hasWidth = true;
            width = length;
        }

        style.ColumnCount = count;
        style.ColumnWidth = width;
    }

    /// <summary>'break-before' / 'break-after' and their legacy 'page-break-before' /
    /// 'page-break-after' aliases write one shared slot holding the CSS Fragmentation 3 keyword.
    /// The legacy name's own set, and the 'always' → 'page' fold it needs, are one table with the
    /// CSSOM's storage and the computed surface's re-spelling — see <see cref="LegacyBreakAlias"/>.
    /// Null (a value off the name's list) leaves the property untouched.</summary>
    private static string? ParseBreakBetween(string name, string value)
    {
        // A legacy name is judged by its OWN set, so a modern keyword it never knew ('recto') is not
        // let in through the fold.
        if (LegacyBreakAlias.IsLegacyName(name)) return LegacyBreakAlias.StoredValue(name, value);
        var word = value.Trim().ToLowerInvariant();
        return IsModernBreakBetweenWord(word) ? word : null;
    }

    private static bool IsModernBreakBetweenWord(string word) => word is "auto" or "avoid" or "avoid-page"
        or "page" or "left" or "right" or "recto" or "verso" or "avoid-column" or "column";

    /// <summary>'break-inside' and its 'page-break-inside' alias. The modern name takes
    /// 'auto avoid avoid-page avoid-column'; the legacy name only 'auto avoid' (measured).</summary>
    private static string? ParseBreakInside(string name, string value)
    {
        if (LegacyBreakAlias.IsLegacyName(name)) return LegacyBreakAlias.StoredValue(name, value);
        var word = value.Trim().ToLowerInvariant();
        return IsModernBreakInsideWord(word) ? word : null;
    }

    private static bool IsModernBreakInsideWord(string word) =>
        word is "auto" or "avoid" or "avoid-page" or "avoid-column";

    private static void ParseTabSize(ComputedStyle style, string value)
    {
        string text = value.Trim();
        // A number with a unit is a <length>, resolved against this element's font at
        // computed-value time; a bare number counts space advances and stays unitless
        // (CSS Text 4 §3.4, measured: '4em' at a 12px font computes '48px').
        bool hasUnit = text.Length > 0 && !char.IsAsciiDigit(text[text.Length - 1]) && text[^1] != '.';
        if (hasUnit && Length.TryParse(text, out var length) && length is not AutoLength)
        {
            float px = length.ToPixels(style.FontSize, style.RootFontSizeOrInitial, 0f, 0f);
            if (px < 0) return;   // a negative tab size is out of range and drops the declaration
            style.TabSizePx = px;
            style.TabSize = 8;
            return;
        }
        if (!float.TryParse(text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float size) || size < 0)
            return;
        style.TabSize = size;
        style.TabSizePx = null;
    }

    public static GridAutoFlowType ParseGridAutoFlow(string value)
    {
        var lower = value.ToLowerInvariant();
        bool column = lower.Contains("column");
        bool dense = lower.Contains("dense");
        if (column) return dense ? GridAutoFlowType.ColumnDense : GridAutoFlowType.Column;
        if (dense) return GridAutoFlowType.Dense;
        return GridAutoFlowType.Row;
    }

    public static void ParseGridTemplateShorthand(string value, ComputedStyle style)
    {
        if (value.Trim() == "none")
        {
            style.GridTemplateRows = null;
            style.GridTemplateColumns = null;
            style.GridTemplateAreas = null;
            return;
        }

        // Split on the top-level '/' — left = rows (+ named areas), right = columns.
        int slash = -1;
        int depth = 0;
        bool inQuote = false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '"') inQuote = !inQuote;
            else if (!inQuote && c == '(') depth++;
            else if (!inQuote && c == ')') depth--;
            else if (!inQuote && depth == 0 && c == '/') { slash = i; break; }
        }
        string left = (slash >= 0 ? value[..slash] : value).Trim();
        string right = slash >= 0 ? value[(slash + 1)..].Trim() : "";

        // A leading string token means the row list is written as named-area rows:
        //   "head head" 20px "side main" 1fr
        // Each quoted string is one row; the bare tokens after it are that row's
        // track size. Also feed the area rows to grid-template-areas.
        if (left.Contains('"'))
        {
            var areaRows = new List<string>();
            var rowSizes = new List<string>();
            int j = 0;
            while (j < left.Length)
            {
                while (j < left.Length && char.IsWhiteSpace(left[j])) j++;
                if (j >= left.Length) break;
                if (left[j] == '"')
                {
                    int end = left.IndexOf('"', j + 1);
                    if (end < 0) break;
                    string row = left[(j + 1)..end].Trim();
                    areaRows.Add(row);
                    j = end + 1;
                    // Trailing size token for this row (optional).
                    int k = j;
                    while (k < left.Length && char.IsWhiteSpace(left[k])) k++;
                    int start = k;
                    while (k < left.Length && left[k] != '"') k++;
                    string size = left[start..k].Trim();
                    rowSizes.Add(string.IsNullOrEmpty(size) ? "auto" : size);
                    j = k;
                }
                else
                {
                    // Bare track tokens mixed in (rare); collect until next string.
                    int start = j;
                    while (j < left.Length && left[j] != '"') j++;
                    string extra = left[start..j].Trim();
                    if (extra.Length > 0)
                        rowSizes.Add(extra);
                }
            }
            style.GridTemplateAreas = CanonicalGridTemplateAreas(string.Join(",", areaRows));
            style.GridTemplateRows = string.Join(" ", rowSizes);
        }
        else
        {
            style.GridTemplateRows = left.Length > 0 ? left : null;
        }

        if (slash >= 0)
            style.GridTemplateColumns = right.Length > 0 ? right : "none";
    }

    public static void ParseFlexFlow(string value, ComputedStyle style)
    {
        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            var lower = part.ToLowerInvariant();
            if (lower is "row" or "row-reverse" or "column" or "column-reverse")
                style.FlexDirection = ParseFlexDirection(part);
            else if (lower is "nowrap" or "wrap" or "wrap-reverse")
                style.FlexWrap = ParseFlexWrap(part);
        }
    }

    /// <summary>Writing Modes 4 §3 plus §3.2's legacy spellings. The four-word forms from the draft
    /// all stand and each computes to the modern mode it means (measured: 'tb' and 'tb-rl' both read
    /// 'vertical-rl', 'tb-lr' reads 'vertical-lr', and 'lr', 'rl', 'lr-tb' and 'rl-tb' all read
    /// 'horizontal-tb'); the two sideways modes are values of their own and keep their spelling.</summary>
    public static WritingModeType ParseWritingMode(string value) => value.ToLowerInvariant() switch
    {
        "vertical-rl" or "tb" or "tb-rl" => WritingModeType.VerticalRl,
        "vertical-lr" or "tb-lr" => WritingModeType.VerticalLr,
        "sideways-lr" => WritingModeType.SidewaysLr,
        "sideways-rl" => WritingModeType.SidewaysRl,
        _ => WritingModeType.HorizontalTb
    };

    public static HyphensType ParseHyphens(string value) => value.ToLowerInvariant() switch
    {
        "manual" => HyphensType.Manual,
        "auto" => HyphensType.Auto,
        _ => HyphensType.None
    };

    public static LineBreakType ParseLineBreak(string value) => value.ToLowerInvariant() switch
    {
        "loose" => LineBreakType.Loose,
        "normal" => LineBreakType.Normal,
        "strict" => LineBreakType.Strict,
        "anywhere" => LineBreakType.Anywhere,
        _ => LineBreakType.Auto
    };

    /// <summary>Say a timing function the way the reference engine prints it (CSS Easing 1 §3.6).
    /// A <c>steps()</c> jump term that is the default <c>end</c> is left out, and a step count
    /// below two is no value at all; a <c>linear()</c> list has its positions written out for the
    /// stops that did not carry one, evenly from 0% to 100%. Measured: 'steps(2, end)' reads
    /// 'steps(2)', 'steps(1, jump-none)' is dropped, and 'linear(0, 1)' reads
    /// 'linear(0 0%, 1 100%)'.</summary>
    internal static string CanonicalTimingFunction(string value)
    {
        var text = (value ?? string.Empty).Trim();
        var lower = text.ToLowerInvariant();
        if (lower.StartsWith("steps(", StringComparison.Ordinal) && lower.EndsWith(")", StringComparison.Ordinal))
        {
            var inner = text[6..^1];
            var parts = inner.Split(',');
            if (parts.Length is < 1 or > 2) return text;
            if (!int.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var count) || count < 2)
                return text;
            if (parts.Length == 1) return $"steps({count})";
            var jump = parts[1].Trim().ToLowerInvariant();
            return jump == "end" ? $"steps({count})" : $"steps({count}, {jump})";
        }
        if (lower.StartsWith("linear(", StringComparison.Ordinal) && lower.EndsWith(")", StringComparison.Ordinal))
        {
            var stops = Acrux.Core.Css.MaskLayerParser.SplitTopLevel(text[7..^1], ',');
            if (stops.Count < 2) return text;
            var written = new List<string>(stops.Count);
            for (int i = 0; i < stops.Count; i++)
            {
                var words = stops[i].Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length > 2) return text;
                var position = words.Length == 2 ? words[1]
                    : Acrux.Core.Dom.Animations.CssValueTokenizer.Num(100d * i / (stops.Count - 1)) + "%";
                written.Add($"{words[0]} {position}");
            }
            return "linear(" + string.Join(", ", written) + ")";
        }
        return text;
    }

    public static TextJustifyType ParseTextJustify(string value) => value.ToLowerInvariant() switch
    {
        "inter-word" => TextJustifyType.InterWord,
        // 'distribute' is the older spelling of 'inter-character' and the reference engine answers
        // the modern word on both surfaces (measured).
        "inter-character" or "distribute" => TextJustifyType.InterCharacter,
        "none" => TextJustifyType.None,
        _ => TextJustifyType.Auto
    };

    /// <summary>CSS UI 4 §7.2 as this engine reads it: the four physical directions plus the two
    /// logical ones the spec adds. The four start/end spellings are not values here (measured:
    /// 'inline-start' computes 'none'), and neither is a pair of keywords.</summary>
    public static ResizeType ParseResize(string value) => value.ToLowerInvariant() switch
    {
        // 'auto' is the UA's own choice, and the choice it makes is 'both': the reference engine
        // answers the computed value of 'resize: auto' with 'both' for a div, a span and an image,
        // with and without an overflow (measured). The block still prints the word the page wrote.
        "auto" => ResizeType.Both,
        "both" => ResizeType.Both,
        "horizontal" => ResizeType.Horizontal,
        "vertical" => ResizeType.Vertical,
        "block" => ResizeType.Block,
        "inline" => ResizeType.Inline,
        _ => ResizeType.None
    };

    /// <summary>
    /// CSS Containment 3 §2: 'contain' is a keyword list, so 'size layout' is the union of
    /// two bits rather than a sixth state. The whole declaration is invalid when a keyword
    /// repeats or is unknown (reference engine: 'contain: size size' and 'contain: auto'
    /// both compute to 'none'), and the two set keywords 'strict'/'content' only stand alone.
    /// </summary>
    public static ContainType ParseContain(string value)
    {
        var tokens = (value ?? string.Empty).Trim().ToLowerInvariant()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) return ContainType.None;
        if (tokens.Length == 1)
        {
            if (tokens[0] == "none") return ContainType.None;
            if (tokens[0] == "strict") return ContainType.Strict;
            if (tokens[0] == "content") return ContainType.Content;
        }
        ContainType result = ContainType.None;
        foreach (var token in tokens)
        {
            ContainType bit = token switch
            {
                "size" => ContainType.Size,
                "inline-size" => ContainType.InlineSize,
                "layout" => ContainType.Layout,
                "style" => ContainType.Style,
                "paint" => ContainType.Paint,
                _ => ContainType.None,
            };
            if (bit == ContainType.None || (result & bit) != 0) return ContainType.None;
            result |= bit;
        }
        return result;
    }

    /// <summary>The computed value in the reference engine's canonical order — size, layout,
    /// style, paint — collapsing the full sets back to the 'strict'/'content' keywords.</summary>
    public static string FormatContain(ContainType contain)
    {
        if (contain == ContainType.None) return "none";
        if (contain == ContainType.Strict) return "strict";
        if (contain == ContainType.Content) return "content";
        var parts = new List<string>(4);
        if ((contain & ContainType.Size) != 0) parts.Add("size");
        if ((contain & ContainType.InlineSize) != 0) parts.Add("inline-size");
        if ((contain & ContainType.Layout) != 0) parts.Add("layout");
        if ((contain & ContainType.Style) != 0) parts.Add("style");
        if ((contain & ContainType.Paint) != 0) parts.Add("paint");
        return string.Join(' ', parts);
    }

    /// <summary>CSS Values 5 §2.2.2 read against Generated Content 3 §5.1: an <c>attr()</c> written
    /// with a comma carries a fallback, and in 'content' that fallback has to be a string — a run of
    /// quoted strings counts. When it is not, the declaration is stored and echoed but the property
    /// computes its initial 'normal' (measured: 'attr(x, url)', 'attr(x, 5px)', 'attr(x, "y" url)',
    /// 'attr(x, url "y")', 'attr(x, )' and 'attr(x, "a", "b")' all compute 'normal', while
    /// 'attr(x, "y")' and 'attr(x, "y" "z")' compute the string). A type in front of the comma does
    /// not rescue a fallback that is not a string ('attr(x type(string), 5px)' is 'normal'), and a
    /// string needs no type at all ('attr(x type(number), "y")' reads '"y"').</summary>
    public static bool ContentHasUnusableAttrFallback(string? value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        var text = value!;
        for (int i = 0; i + 5 <= text.Length; i++)
        {
            if (!text.AsSpan(i, 4).Equals("attr".AsSpan(), StringComparison.OrdinalIgnoreCase)
                || text[i + 4] != '(') continue;
            int depth = 0, close = -1;
            for (int j = i + 4; j < text.Length; j++)
            {
                if (text[j] == '(') depth++;
                else if (text[j] == ')' && --depth == 0) { close = j; break; }
            }
            if (close < 0) return false;
            var inner = text[(i + 5)..close];
            int comma = inner.IndexOf(',');
            if (comma >= 0 && !FallbackIsStringRun(inner[(comma + 1)..])) return true;
            i = close;
        }
        return false;
    }

    /// <summary>Whether an <c>attr()</c> fallback is a &lt;string&gt; — one quoted string, or
    /// several written side by side. A comma anywhere in it belongs to the argument list rather than
    /// to the value, so it makes the run no string at all.</summary>
    private static bool FallbackIsStringRun(string fallback)
    {
        if (fallback.IndexOf(',') >= 0) return false;
        var words = (fallback ?? string.Empty).Trim()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return false;
        foreach (var word in words)
        {
            if (word.Length < 2) return false;
            var quote = word[0];
            if (quote is not ('"' or '\'') || word[^1] != quote) return false;
        }
        return true;
    }

    /// <summary>
    /// 'font-synthesis' (CSS Fonts 4 §6.1) as the reference engine implements it: 'none' alone,
    /// or a duplicate-free list of the three category keywords. Measured value by value: the
    /// 'auto' keyword and the 'bold'/'italic'/'oblique' compatibility spellings are rejected in
    /// the shorthand (they never reach the computed value), 'none' may not appear beside a
    /// category, and a repeated category invalidates the whole declaration. Case-insensitive,
    /// any run of spaces separates the list.
    /// </summary>
    public static bool TryParseFontSynthesis(string value, out FontSynthesisType flags)
    {
        flags = FontSynthesisType.None;
        var tokens = (value ?? string.Empty).Trim()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) return false;
        if (tokens.Length == 1 && tokens[0].Equals("none", StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var token in tokens)
        {
            FontSynthesisType bit = token.ToLowerInvariant() switch
            {
                "weight" => FontSynthesisType.Weight,
                "style" => FontSynthesisType.Style,
                "small-caps" => FontSynthesisType.SmallCaps,
                _ => (FontSynthesisType)0,
            };
            if (bit == 0 || (flags & bit) != 0) { flags = FontSynthesisType.Auto; return false; }
            flags |= bit;
        }
        return true;
    }

    /// <summary>A 'font-synthesis-*' longhand: 'auto' turns that one synthesis on, 'none' off.</summary>
    public static bool TryParseFontSynthesisLonghand(string value, out bool on)
    {
        switch ((value ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "auto": on = true; return true;
            case "none": on = false; return true;
            default: on = false; return false;
        }
    }

    private static FontSynthesisType SetFlag(FontSynthesisType flags, FontSynthesisType bit, bool on) =>
        on ? flags | bit : flags & ~bit;

    /// <summary>The computed value in the reference engine's canonical order. 'auto' is the
    /// initial state but never the serialization — the engine lists the three categories.</summary>
    public static string FormatFontSynthesis(FontSynthesisType synthesis)
    {
        if (synthesis == FontSynthesisType.None) return "none";
        var parts = new List<string>(3);
        if ((synthesis & FontSynthesisType.Weight) != 0) parts.Add("weight");
        if ((synthesis & FontSynthesisType.Style) != 0) parts.Add("style");
        if ((synthesis & FontSynthesisType.SmallCaps) != 0) parts.Add("small-caps");
        return string.Join(' ', parts);
    }

    /// <summary>'contain-intrinsic-size': one or two per-axis sizes, optionally prefixed by
    /// the remembered-size 'auto' that applies to both axes. A bare 'auto' is invalid (the
    /// reference engine computes it to 'none'), as is any percentage.</summary>
    private static void ApplyContainIntrinsicSize(ComputedStyle style, string value)
    {
        var tokens = (value ?? string.Empty).Trim().ToLowerInvariant()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) return;
        int index = 0;
        bool bothAuto = false;
        if (tokens[0] == "auto")
        {
            bothAuto = true;
            index = 1;
            if (tokens.Length == 1) return;
        }
        int remaining = tokens.Length - index;
        if (remaining is < 1 or > 2) return;
        if (tokens.Any(t => t != "none" && t != "auto" && t.Contains('%'))) return;

        var inlineAxis = ParseContainIntrinsicToken(tokens[index]);
        var blockAxis = remaining == 2 ? ParseContainIntrinsicToken(tokens[index + 1]) : inlineAxis;
        if (inlineAxis == null || blockAxis == null) return;
        if (bothAuto)
        {
            inlineAxis = (inlineAxis.Value.Size, true);
            blockAxis = (blockAxis.Value.Size, true);
        }
        SetContainIntrinsic(style, inlineAxis, blockAxis);
    }

    /// <summary>The four longhands. 'inline'/'block' are the logical pair and land on the
    /// physical axis the writing mode selects; 'width'/'height' are unambiguous.</summary>
    private static void ApplyContainIntrinsicAxis(ComputedStyle style, string axis, string value)
    {
        var tokens = (value ?? string.Empty).Trim().ToLowerInvariant()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) return;
        int index = 0;
        bool auto = false;
        if (tokens[0] == "auto")
        {
            auto = true;
            index = 1;
            if (tokens.Length == 1) return;
        }
        if (tokens.Length - index != 1) return;
        if (tokens[^1].Contains('%')) return;
        var parsed = ParseContainIntrinsicToken(tokens[^1]);
        if (parsed == null) return;
        parsed = (parsed.Value.Size, parsed.Value.Auto || auto);
        bool vertical = style.WritingMode.IsVertical();
        switch (axis)
        {
            case "width": SetContainIntrinsic(style, parsed, null); break;
            case "height": SetContainIntrinsic(style, null, parsed); break;
            case "inline": SetContainIntrinsic(style, vertical ? null : parsed, vertical ? parsed : null); break;
            default: SetContainIntrinsic(style, vertical ? parsed : null, vertical ? null : parsed); break;
        }
    }

    /// <summary>One axis value: 'none', or a single non-percentage length. Anything else
    /// (a garbage token, which <see cref="Length.Parse"/> reports as 'auto') is invalid and
    /// makes the caller drop the whole declaration.</summary>
    private static (Length? Size, bool Auto)? ParseContainIntrinsicToken(string token)
    {
        if (token == "none") return (null, false);
        var length = Length.Parse(token);
        return length is AutoLength or IntrinsicLength ? null : (length, false);
    }

    /// <summary>Null for an axis the caller does not touch; a non-null tuple with a null
    /// <c>Size</c> is the explicit 'none', which resets the axis to no fallback.</summary>
    private static void SetContainIntrinsic(ComputedStyle style,
        (Length? Size, bool Auto)? inlineAxis, (Length? Size, bool Auto)? blockAxis)
    {
        if (inlineAxis != null)
        {
            style.ContainIntrinsicWidth = inlineAxis.Value.Size;
            style.ContainIntrinsicWidthIsAuto = inlineAxis.Value.Auto;
        }
        if (blockAxis != null)
        {
            style.ContainIntrinsicHeight = blockAxis.Value.Size;
            style.ContainIntrinsicHeightIsAuto = blockAxis.Value.Auto;
        }
    }

    /// <summary>The computed text of the contain-intrinsic pair, e.g. 'auto 30px'.</summary>
    public static string FormatContainIntrinsic(ComputedStyle style)
    {
        string Axis(Length? size, bool auto)
        {
            if (size == null) return auto ? "auto none" : "none";
            return (auto ? "auto " : "") + size.ToCssString();
        }
        var inlineText = Axis(style.ContainIntrinsicWidth, style.ContainIntrinsicWidthIsAuto);
        var blockText = Axis(style.ContainIntrinsicHeight, style.ContainIntrinsicHeightIsAuto);
        return inlineText == blockText ? inlineText : $"{inlineText} {blockText}";
    }


    public static ContentVisibilityType ParseContentVisibility(string value) => value.ToLowerInvariant() switch
    {
        "auto" => ContentVisibilityType.Auto,
        "hidden" => ContentVisibilityType.Hidden,
        _ => ContentVisibilityType.Visible
    };

    /// <summary>CSS Fonts 4 §8.6: the metric a 'font-size-adjust' ratio is measured from, the ratio
    /// the engine can hold, and the text both are printed as — in that order, with the metric folded
    /// to lower case and a bare number keeping its own spelling. 'ex-height' is the metric a bare
    /// number already means, so the reference engine writes no word for it (measured: 'ex-height 0.5'
    /// and 'EX-HEIGHT 0.5' each read '0.5'), while 'cap-height 0.8' keeps its word (measured). Null
    /// text for a shape the property does not take, which leaves the declaration to the grammar.</summary>
    public static (string? Tag, float? Ratio, string? Text) CanonicalFontSizeAdjust(string value)
    {
        var parts = ShorthandExpander.SplitShorthand(value);
        if (parts.Count is < 1 or > 2) return (null, null, null);
        string? tag = null;
        var ratio = parts[^1];
        if (parts.Count == 2)
        {
            if (!Acrux.Core.Css.CssValueGrammar.IsFontSizeAdjustMetricText(parts[0]))
                return (null, null, null);
            tag = parts[0].ToLowerInvariant();
            if (tag == "ex-height") tag = null;
        }
        else if (Acrux.Core.Css.CssValueGrammar.IsFontSizeAdjustMetricText(parts[0]))
            return (null, null, null);
        if (!Acrux.Core.Css.CssValueGrammar.IsFontSizeAdjustRatioText(ratio)) return (null, null, null);
        float? number = float.TryParse(ratio, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed >= 0
            ? parsed : null;
        return (tag, number, (tag != null ? tag + " " : "") + ratio.ToLowerInvariant());
    }

    /// <summary>CSS Color Adjust 1 §5.3 plus the word this reference engine shipped beside it:
    /// 'preserve-parent-color' asks for the colour of the box above, and it is a value of its own,
    /// not a variant of 'auto' (measured: it echoes itself and computes itself).</summary>
    public static ForcedColorAdjustType ParseForcedColorAdjust(string value) =>
        value.Trim().ToLowerInvariant() switch
        {
            "none" => ForcedColorAdjustType.None,
            "preserve-parent-color" => ForcedColorAdjustType.PreserveParentColor,
            _ => ForcedColorAdjustType.Auto
        };

    public static ImageRenderingType ParseImageRendering(string value) => value.ToLowerInvariant() switch
    {
        "crisp-edges" => ImageRenderingType.CrispEdges,
        "pixelated" => ImageRenderingType.Pixelated,
        // The prefixed spelling this reference engine still takes. It is its own word in the CSSOM
        // and paints the way 'crisp-edges' does (measured: both echo themselves and inherit).
        "-webkit-optimize-contrast" => ImageRenderingType.WebkitOptimizeContrast,
        _ => ImageRenderingType.Auto
    };

    public static MixBlendModeType ParseMixBlendMode(string value) => value.ToLowerInvariant() switch
    {
        "multiply" => MixBlendModeType.Multiply,
        "screen" => MixBlendModeType.Screen,
        "overlay" => MixBlendModeType.Overlay,
        "darken" => MixBlendModeType.Darken,
        "lighten" => MixBlendModeType.Lighten,
        "color-dodge" => MixBlendModeType.ColorDodge,
        "color-burn" => MixBlendModeType.ColorBurn,
        "hard-light" => MixBlendModeType.HardLight,
        "soft-light" => MixBlendModeType.SoftLight,
        "difference" => MixBlendModeType.Difference,
        "exclusion" => MixBlendModeType.Exclusion,
        "hue" => MixBlendModeType.Hue,
        "saturation" => MixBlendModeType.Saturation,
        "color" => MixBlendModeType.Color,
        "luminosity" => MixBlendModeType.Luminosity,
        // Compositing's word, which 'mix-blend-mode' takes and 'background-blend-mode' does not
        // (measured: the same spelling stands in one property and falls in the other).
        "plus-lighter" => MixBlendModeType.PlusLighter,
        _ => MixBlendModeType.Normal
    };

    /// <summary>'background-blend-mode' is a list, one blend per background layer, and this engine
    /// paints one blend for the box: the reference engine's computed value is the FIRST layer's word
    /// (measured: 'multiply, screen' computes 'multiply' while the CSSOM still echoes both). A pair
    /// written without the commas is refused by the grammar, so only a list reaches here.</summary>
    public static BackgroundBlendModeType ParseBackgroundBlendMode(string value)
        => value.Split(',')[0].Trim().ToLowerInvariant() switch
    {
        "multiply" => BackgroundBlendModeType.Multiply,
        "screen" => BackgroundBlendModeType.Screen,
        "overlay" => BackgroundBlendModeType.Overlay,
        "darken" => BackgroundBlendModeType.Darken,
        "lighten" => BackgroundBlendModeType.Lighten,
        "color-dodge" => BackgroundBlendModeType.ColorDodge,
        "color-burn" => BackgroundBlendModeType.ColorBurn,
        "hard-light" => BackgroundBlendModeType.HardLight,
        "soft-light" => BackgroundBlendModeType.SoftLight,
        "difference" => BackgroundBlendModeType.Difference,
        "exclusion" => BackgroundBlendModeType.Exclusion,
        "hue" => BackgroundBlendModeType.Hue,
        "saturation" => BackgroundBlendModeType.Saturation,
        "color" => BackgroundBlendModeType.Color,
        "luminosity" => BackgroundBlendModeType.Luminosity,
        _ => BackgroundBlendModeType.Normal
    };

    public static OverscrollBehaviorType ParseOverscrollBehavior(string value) => value.ToLowerInvariant() switch
    {
        "contain" => OverscrollBehaviorType.Contain,
        "none" => OverscrollBehaviorType.None,
        _ => OverscrollBehaviorType.Auto
    };

    /// <summary>'overscroll-behavior' is the two-axis shorthand (CSS Overscroll Behavior 1 §3):
    /// one keyword sets both axes, two set the x axis and then the y axis. Reading the whole
    /// value as a single keyword left 'contain none' at the initial 'auto' on both.</summary>
    public static void ApplyOverscrollBehavior(ComputedStyle style, string value)
    {
        var parts = ShorthandExpander.SplitShorthand(value).ToArray();
        var x = parts.Length > 0 ? ParseOverscrollBehavior(parts[0]) : OverscrollBehaviorType.Auto;
        var y = parts.Length > 1 ? ParseOverscrollBehavior(parts[1]) : x;
        style.OverscrollBehaviorX = x;
        style.OverscrollBehaviorY = y;
        // The scalar the engine carried before the axes were modelled stays the x axis, which
        // is what one keyword always meant for it.
        style.OverscrollBehavior = x;
    }

    public static float ParseZoom(string value)
    {
        // A zoom that is nothing is no scale. The reference engine keeps the authored '0' as the
        // specified value and answers the computed one with '1' (measured: 'zoom: 0' and 'zoom: 0%'
        // each compute '1', while 'zoom: 0.0001' computes itself), and a layout that multiplied by
        // the zero would collapse the box the engine is meant to leave alone. A negative never
        // reaches here — the grammar refuses it.
        float zoom = value.EndsWith("%") && float.TryParse(value[..^1], out var pct)
            ? pct / 100f
            : float.TryParse(value, out var num) ? num : 1f;
        return zoom > 0 ? zoom : 1f;
    }

    public static void ParseGap(string value, ComputedStyle style)
    {
        var parts = ShorthandExpander.SplitShorthand(value).ToArray();
        if (parts.Length == 0) return;
        // 'gap' is <'row-gap'> <'column-gap'>?, and each side is 'normal' | <length-percentage>
        // (CSS Box Alignment 3 §3.1). One bad side discards the whole declaration, so both sides
        // are checked before either is written.
        if (parts.Length > 1 && !IsGapValue(parts[1])) return;
        if (!IsGapValue(parts[0])) return;
        SetGap(style, parts[0], row: true);
        SetGap(style, parts.Length > 1 ? parts[1] : parts[0], row: false);
    }

    private static bool IsGapValue(string token) =>
        IsNormalGapKeyword(token) || Length.TryParse(token, out _);

    /// <summary>Writes one gap side, keeping the 'normal' spelling next to the zero it lays out
    /// as so that the computed value can report the keyword back.</summary>
    /// <summary>The count a column layout is asked for: an &lt;integer&gt; of one or more, with a
    /// value written past the range the engine keeps stored at the top of it (CSS Syntax 3 §4.3.12,
    /// measured: 'column-count: 2147483648' is kept as 2147483647 and computes 65535, while '0',
    /// '-1' and '1.5' leave the count where it was).</summary>
    private static int ParseColumnCount(string value)
    {
        var token = value.Trim();
        if (token.Length == 0) return 0;
        foreach (var c in token)
            if (!char.IsAsciiDigit(c) && c != '+' && c != '-') return 0;
        if (!double.TryParse(token, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var n)
            || double.IsNaN(n) || double.IsInfinity(n) || n < 1) return 0;
        return n >= int.MaxValue ? int.MaxValue : (int)n;
    }

    private static void SetGap(ComputedStyle style, string token, bool row)
    {
        if (IsNormalGapKeyword(token))
        {
            if (row) { style.RowGap = new PixelLength(0); style.RowGapIsNormal = true; }
            else { style.ColumnGap = new PixelLength(0); style.ColumnGapIsNormal = true; }
            return;
        }
        if (!Length.TryParse(token, out _)) return;
        var length = Length.Parse(token);
        if (row) { style.RowGap = length; style.RowGapIsNormal = false; }
        else { style.ColumnGap = length; style.ColumnGapIsNormal = false; }
    }

    /// <summary>Writes one side of the two scroll insets (CSS Scroll Snap 1 §6.1). The sides are
    /// numbered in the order the box shorthands fill them — top, right, bottom, left of
    /// 'scroll-margin', then the same four of 'scroll-padding'. 'auto' is the zero the property
    /// starts at, a percentage is not a value of it, and anything the length parser rejects
    /// leaves the side on its initial value.</summary>
    private static void SetScrollInset(ComputedStyle style, string value, int side)
    {
        var token = value.Trim().ToLowerInvariant();
        Length? length;
        // 'auto' is a value of 'scroll-padding' and not of 'scroll-margin' (measured: a margin side
        // written 'auto' is dropped, while a padding side keeps the word). It means the zero the
        // property starts at, so it lays out as one; the AutoLength is what lets the computed
        // surface say the word back.
        if (token == "auto") length = side >= 4 ? AutoLength.Instance : new PixelLength(0);
        else if (!Length.TryParse(token, out _)) return;
        else
        {
            var parsed = Length.Parse(token);
            // A margin side takes no percentage at all (measured: 'scroll-margin-top: 50%' is
            // dropped), and a padding side keeps the one it wrote — the scrollport it would
            // resolve against is not known at computed-value time, so '50%' prints as '50%'.
            if (parsed is PercentLength && side < 4) return;
            length = parsed;
        }
        switch (side)
        {
            case 0: style.ScrollMarginTop = length; break;
            case 1: style.ScrollMarginRight = length; break;
            case 2: style.ScrollMarginBottom = length; break;
            case 3: style.ScrollMarginLeft = length; break;
            case 4: style.ScrollPaddingTop = length; break;
            case 5: style.ScrollPaddingRight = length; break;
            case 6: style.ScrollPaddingBottom = length; break;
            case 7: style.ScrollPaddingLeft = length; break;
        }
    }

    /// <summary>'normal' is a legal value of 'row-gap', 'column-gap' and 'gap' and is also
    /// their initial value (CSS Box Alignment 3 §3.1). It lays out as zero, which is why the
    /// engine can keep the length it parsed and only remember the spelling — but the computed
    /// value of a box that was told 'normal' is 'normal', not '0px' (measured).</summary>
    private static bool IsNormalGapKeyword(string token) =>
        token.Trim().Equals("normal", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Parses a 'box-shadow' value into a list of shadows. Supports the 'inset'
    /// keyword (anywhere before the lengths) and multiple comma-separated shadows.
    /// Mirrors the CSS box-shadow grammar: [inset? && <length>{2,4} && <color>?]# .
    /// </summary>
    public static List<BoxShadowValue>? ParseBoxShadow(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Trim() == "none")
            return null;

        var list = new List<BoxShadowValue>();
        foreach (var part in SplitCommaOutsideParens(value))
        {
            var shadow = ParseBoxShadowComponent(part);
            if (shadow != null)
                list.Add(shadow);
        }
        return list.Count > 0 ? list : null;
    }

    /// <summary>Canonical form of 'grid-template-areas' (CSS Grid 1 §7.2): one row per quoted
    /// string, cells separated by a single space, rows separated by a single space — the shape
    /// the computed value has. It is stored like this because both spellings reach the same
    /// property: the authored '"a a" "b c"', and the bare rows the 'grid-template' parser hands
    /// over as 'a a,b c'.</summary>
    public static string? CanonicalGridTemplateAreas(string value)
    {
        var text = value.Trim();
        if (text.Length == 0 || text.Equals("none", StringComparison.OrdinalIgnoreCase)) return null;

        var rows = new List<string>();
        if (text.Contains('"'))
        {
            int i = 0;
            while (i < text.Length)
            {
                if (text[i] != '"') { i++; continue; }
                int end = text.IndexOf('"', i + 1);
                if (end < 0) break;
                rows.Add(CanonicalAreaRow(text[(i + 1)..end]));
                i = end + 1;
            }
        }
        else
        {
            foreach (var row in text.Split(',')) rows.Add(CanonicalAreaRow(row));
        }
        return rows.Count == 0 ? null : string.Join(" ", rows.Select(r => $"\"{r}\""));
    }

    /// <summary>The cells of one area row, collapsed to a single space between them.</summary>
    private static string CanonicalAreaRow(string row) =>
        string.Join(' ', row.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Splits a value on commas that are not inside parentheses, so that
    /// multiple box-shadows separate correctly while rgba()/rgb() color functions
    /// stay intact.</summary>
    public static IEnumerable<string> SplitCommaOutsideParens(string value)
    {
        int depth = 0;
        int start = 0;
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '(') depth++;
            else if (value[i] == ')') depth--;
            else if (value[i] == ',' && depth == 0)
            {
                yield return value[start..i];
                start = i + 1;
            }
        }
        yield return value[start..];
    }

    /// <summary>One layer of 'box-shadow': <c>[inset? &amp;&amp; &lt;length&gt;{2,4} &amp;&amp; &lt;color&gt;?]</c>
    /// (CSS Backgrounds 3 §4.3). The grammar is unordered — the keyword, the lengths and the
    /// colour may come in any order — so each token is classified first and the lengths are
    /// then assigned in their grammatical order offset-x, offset-y, blur, spread. A layer with
    /// fewer than two or more than four lengths is not a shadow and is dropped.</summary>
    public static BoxShadowValue? ParseBoxShadowComponent(string component)
    {
        var parts = ShorthandExpander.SplitShorthand(component.Trim()).ToArray();
        if (parts.Length == 0) return null;

        bool inset = false;
        var lengths = new List<float>(4);
        var color = new List<string>(4);
        foreach (var raw in parts)
        {
            var token = raw.Trim();
            if (token.Equals("inset", StringComparison.OrdinalIgnoreCase)) { inset = true; continue; }
            if (!ColorParser.LooksLikeColor(token) && ParseSize(token) is float px)
            {
                if (lengths.Count < 4) lengths.Add(px);
                continue;
            }
            color.Add(token);
        }

        if (lengths.Count is < 2 or > 4 || color.Count > 1) return null;
        // A shadow with no colour paints in the element's own 'currentColor' (CSS Backgrounds 3 §5.3),
        // fully opaque — not a fixed translucent black. The colour is resolved where the element's
        // computed colour is known (paint and the computed surface), so the flag is what is stored.
        var shadowColor = color.Count > 0 ? ColorParser.Parse(string.Join(" ", color)) : default;
        return new BoxShadowValue(shadowColor, lengths[0], lengths[1],
            lengths.Count > 2 ? lengths[2] : 0f, lengths.Count > 3 ? lengths[3] : 0f, inset,
            ColorIsCurrentColor: color.Count == 0);
    }

    public static bool TryParseLength(string token, out float value)
    {
        value = 0;
        var t = token.Trim();
        if (t.EndsWith("px", StringComparison.OrdinalIgnoreCase) && float.TryParse(t[..^2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value))
            return true;
        if (t.EndsWith("em", StringComparison.OrdinalIgnoreCase) && float.TryParse(t[..^2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value))
        {
            value *= 16;
            return true;
        }
        if (float.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value))
            return true;
        return false;
    }

    /// <summary>
    /// The computed value of a legacy property that no layout step reads. The reference engine
    /// still resolves such a value the way it resolves any other of that type — a colour to its
    /// <c>rgb()</c> form, a font-relative length to pixels, <c>currentcolor</c> to the element's
    /// own colour — and it inherits the resolved text rather than the authored one (measured:
    /// <c>-webkit-text-fill-color: red</c> computes to <c>rgb(255, 0, 0)</c>, and
    /// <c>-webkit-text-stroke-width: 2em</c> on a 20px box to <c>40px</c>). Percentages, keywords
    /// and plain numbers are already computed values and stay as they were written.
    /// </summary>
    public static string ComputeLegacyDeclaredValue(string name, string text, ComputedStyle style,
        float viewportWidth, float viewportHeight)
    {
        switch (name.ToLowerInvariant())
        {
            case "-webkit-text-fill-color":
            case "-webkit-text-stroke-color":
            case "-webkit-tap-highlight-color":
                return LegacyColorText(text, style);
            case "-webkit-text-stroke-width":
                return string.Join(" ", SplitTopLevelWords(text).Select(word =>
                    StrokeWidthKeyword(word, style)
                    ?? LegacyLengthText(word, style, viewportWidth, viewportHeight)));
            case "-webkit-mask-box-image-outset":
            case "-webkit-mask-box-image-width":
                return string.Join(" ", SplitTopLevelWords(text).Select(word =>
                    LegacyLengthText(word, style, viewportWidth, viewportHeight)));
            case "-webkit-text-stroke":
                return StrokePairText(text, style, viewportWidth, viewportHeight);
            default:
                return text;
        }
    }

    internal static List<string> SplitTopLevelWords(string text)
    {
        var words = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '(') depth++;
            else if (c == ')') depth = Math.Max(0, depth - 1);
            else if (depth == 0 && char.IsWhiteSpace(c))
            {
                if (i > start) words.Add(text[start..i]);
                start = i + 1;
            }
        }
        if (text.Length > start) words.Add(text[start..]);
        return words;
    }

    private static bool IsColorWord(string word) => ColorParser.IsColorToken(word)
        || word.Equals("currentcolor", StringComparison.OrdinalIgnoreCase);

    private static string LegacyColorText(string word, ComputedStyle style)
    {
        if (word.Equals("currentcolor", StringComparison.OrdinalIgnoreCase))
            return CssColorText.FromColor(style.Color);
        if (!ColorParser.IsColorToken(word)) return word;
        return CssColorText.FromColor(ColorParser.Parse(word, style));
    }

    /// <summary>The three border-width keywords as the text stroke prices them: a fraction of the
    /// font rather than a fixed pixel count, and the ladder is the border's own scaled to the font
    /// (measured on a 14px box: 'thin' computes '0.291667px' = 14/48, 'medium' '0.875px' = 3·14/48
    /// and 'thick' '1.45833px' = 5·14/48, where the same words on a border are 1, 3 and 5px).
    /// Null for every other word, which is a length and priced as one.</summary>
    private static string? StrokeWidthKeyword(string word, ComputedStyle style) =>
        word.ToLowerInvariant() switch
        {
            "thin" => StrokeThicknessText(style, 1),
            "medium" => StrokeThicknessText(style, 3),
            "thick" => StrokeThicknessText(style, 5),
            _ => null,
        };

    private static string StrokeThicknessText(ComputedStyle style, int steps) =>
        Acrux.Core.Dom.Animations.CssValueTokenizer.Num(style.FontSize * steps / 48f) + "px";

    /// <summary>The text stroke's computed value, which is always a pair: the width the page wrote
    /// or the initial zero, and the colour it wrote or the colour it is drawn in, because the
    /// reference engine answers both halves even when one was never mentioned (measured:
    /// '-webkit-text-stroke: 1px' computes '1px rgb(9, 9, 9)', 'red' computes
    /// '0px rgb(255, 0, 0)', and a box that wrote nothing computes '0px rgb(9, 9, 9)').</summary>
    private static string StrokePairText(string text, ComputedStyle style,
        float viewportWidth, float viewportHeight)
    {
        string? width = null, colour = null;
        foreach (var word in SplitTopLevelWords(text))
        {
            if (colour == null && (IsColorWord(word)
                || word.Equals("currentcolor", StringComparison.OrdinalIgnoreCase)))
            {
                colour = LegacyColorText(word, style);
                continue;
            }
            if (width == null)
                width = StrokeWidthKeyword(word, style)
                    ?? LegacyLengthText(word, style, viewportWidth, viewportHeight);
        }
        return (width ?? "0px") + " " + (colour ?? CssColorText.FromColor(style.Color));
    }

    /// <summary>CSS Inline 3 §4.1's ascent with its side of the line. The reference engine prints
    /// the number first whichever order the page wrote, and folds its keyword to lower case
    /// (measured: 'drop 2', '2 drop' and 'DROP 2' each read '2 drop'), while a value with no keyword
    /// keeps the number pair's own spelling. Null for a text that is no value of the property at
    /// all: the applier then stores the initial, and the declaration printer leaves the text alone
    /// for the grammar to refuse.</summary>
    public static string? CanonicalInitialLetterText(string value)
    {
        var parts = ShorthandExpander.SplitShorthand(value);
        if (parts.Count == 1 && parts[0].Equals("normal", StringComparison.OrdinalIgnoreCase))
            return "normal";
        var word = parts.FirstOrDefault(p => p.Equals("drop", StringComparison.OrdinalIgnoreCase)
                                          || p.Equals("raise", StringComparison.OrdinalIgnoreCase));
        if (word == null)
        {
            var pair = CanonicalNumberPair(value, "\0");
            return pair == "\0" ? null : pair;
        }
        var numbers = parts.Where(p => !p.Equals(word, StringComparison.OrdinalIgnoreCase)).ToList();
        if (numbers.Count != 1
            || !double.TryParse(numbers[0], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var ascent)
            || ascent <= 0) return null;
        return Acrux.Core.Dom.Animations.CssValueTokenizer.Num(ascent) + " "
             + word.ToLowerInvariant();
    }

    /// <summary>One number, or a pair of them, kept in the spelling the reference engine prints:
    /// the tokens lower-cased and joined with one space, and anything the grammar will not take left
    /// at the property's initial.</summary>
    private static string CanonicalNumberPair(string value, string initial)
    {
        var parts = ShorthandExpander.SplitShorthand(value);
        if (parts.Count is < 1 or > 2) return initial;
        if (parts.Count == 1 && parts[0].Equals(initial, StringComparison.OrdinalIgnoreCase))
            return initial;
        foreach (var part in parts)
            if (!double.TryParse(part, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var number)
                || number <= 0) return initial;
        return string.Join(" ", parts.Select(part =>
            Acrux.Core.Dom.Animations.CssValueTokenizer.Num(
                double.Parse(part, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture))));
    }

    private static string LegacyLengthText(string word, ComputedStyle style,
        float viewportWidth, float viewportHeight)
    {
        if (word.Length == 0) return word;
        if (word.Equals("auto", StringComparison.OrdinalIgnoreCase)
            || word.Equals("fill", StringComparison.OrdinalIgnoreCase)) return word;
        var length = Length.Parse(word);
        if (length is AutoLength) return word;
        return style.ComputedLengthCss(length, viewportWidth, viewportHeight);
    }

    public static bool EvaluateSupportsCondition(string condition)
    {
        if (string.IsNullOrWhiteSpace(condition)) return true;

        // Handle 'not' prefix
        bool negate = false;
        var trimmed = condition.Trim();
        if (trimmed.StartsWith("not ", StringComparison.OrdinalIgnoreCase))
        {
            negate = true;
            trimmed = trimmed[4..].Trim();
        }

        // Handle 'and' / 'or' combinators (simple version)
        if (trimmed.Contains(" and ", StringComparison.OrdinalIgnoreCase))
        {
            var parts = trimmed.Split(new[] { " and " }, StringSplitOptions.RemoveEmptyEntries);
            bool result = true;
            foreach (var part in parts)
                result = result && EvaluateSingleSupportsCondition(part.Trim());
            return negate ? !result : result;
        }
        if (trimmed.Contains(" or ", StringComparison.OrdinalIgnoreCase))
        {
            var parts = trimmed.Split(new[] { " or " }, StringSplitOptions.RemoveEmptyEntries);
            bool result = false;
            foreach (var part in parts)
                result = result || EvaluateSingleSupportsCondition(part.Trim());
            return negate ? !result : result;
        }

        bool eval = EvaluateSingleSupportsCondition(trimmed);
        return negate ? !eval : eval;
    }

    /// <summary>Evaluate the one condition of an <c>@supports</c> — a declaration, a parenthesised
    /// group or a <c>selector()</c>-style function — as the parser reads it. This used to be a second,
    /// hand-maintained list of which properties the engine supports, and it had drifted from the
    /// grammar the declarations themselves are gated by: <c>@supports(transform: bogus)</c> answered
    /// yes while <c>CSS.supports</c> said no. One predicate now decides all three channels
    /// (CSS Conditional 5 §5.1).</summary>
    public static bool EvaluateSingleSupportsCondition(string condition) =>
        Acrux.Core.Css.Tokenizer.CssParserImpl.SupportsConditionMatches(condition);

    public static string GetOriginalShorthand(string longhand)
    {
        return longhand switch
        {
            var s when s.StartsWith("margin-") => "margin",
            var s when s.StartsWith("padding-") => "padding",
            var s when s.StartsWith("border-top-") || s.StartsWith("border-right-") || s.StartsWith("border-bottom-") || s.StartsWith("border-left-") => "border",
            var s when s.StartsWith("flex-") => "flex",
            var s when s.StartsWith("grid-") => "grid",
            _ => longhand
        };
    }
}

