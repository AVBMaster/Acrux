using System.Globalization;
using System.Text;
using Acrux.Core.Css;
using Acrux.Core.Css.Properties;

namespace Acrux.Core.Dom.Animations;

/// <summary>
/// Reads a property's current computed value off a <see cref="ComputedStyle"/> as
/// canonical CSS text.
///
/// Two consumers need this and nothing else provides it: transitions need a
/// before-change value to animate from, and <c>@keyframes</c> need the element's
/// underlying value to fill in the implicit 0% / 100% endpoints. Emitting text
/// (rather than typed values) keeps the engine aligned with the rest of the
/// style system, which is declaration-shaped throughout.
/// </summary>
public static class ComputedValueSerializer
{
    /// <summary>
    /// The computed value of <paramref name="property"/>, or null when the
    /// property is not tracked for animation.
    /// </summary>
    public static string? Get(ComputedStyle style, string property)
        => Get(style, property, includeShorthands: false);

    /// <summary>
    /// The computed value of <paramref name="property"/>.
    /// </summary>
    /// <param name="includeShorthands">Whether a shorthand may answer. A computed style is a
    /// snapshot of every property that applies, so <c>getComputedStyle(el).margin</c> has to
    /// read back the four margins assembled into the shorthand (CSSOM §6, measured); the
    /// animation code, which asks only for the longhand it is about to interpolate, must not
    /// have a list of text handed to it where it expects one value.</param>
    public static string? Get(ComputedStyle style, string property, bool includeShorthands)
    {
        if (style == null || string.IsNullOrEmpty(property)) return null;
        if (Acrux.Core.Css.Resolver.EchoedProperties.Find(property) is { } echo)
        {
            var written = style.GetEchoed(echo.Name);
            // The one entry shape where the word a box writes is not the word the same spelling
            // answers when the box writes nothing ('-webkit-app-region', measured): the second of
            // the two is said outright, not run through the print of the first.
            if (written == null && echo.InitialComputed is { } unwritten) return unwritten;
            written ??= echo.Initial;
            // The entries that say something in the computed value that the specified value does
            // not answer it themselves: 'math-depth' the integer, 'offset-rotate' the rotation,
            // a length or position the box it is measured in.
            return echo.ComputedText is { } compute ? compute(written, style) : written;
        }
        var value = ValueOf(style, property);
        if (value != null) return value;
        if (includeShorthands)
        {
            var shorthand = ShorthandValueOf(style, property);
            if (shorthand != null) return shorthand;
        }
        // A legacy '-webkit-' property that no layout step reads still has a computed value: the
        // one the page wrote, or the one measured for an element that wrote nothing (both in
        // snapshots/out/_b257_edge_legacy_grammar.txt). It is answered before the alias fold below
        // because for these names the prefixed spelling IS the property's name.
        if (Acrux.Core.Css.Resolver.CssPropertyTraits.IsLegacyDeclaredOnly(property))
        {
            var written = style.GetDeclaredOnlyValue(property);
            if (written == null)
            {
                // A prefixed spelling whose name the cascade folds onto a property of its own is
                // stored in the twin's slot, not in this bag — so the twin's written value is the
                // answer here, while nothing written still gives this property its own initial
                // (measured: '-webkit-text-orientation: upright' computes 'upright' on the element
                // and on its child, and an untouched box computes 'vertical-right').
                var twin = Acrux.Core.Css.Properties.CssPropertyIdExtensions
                    .BehaviourName(property);
                if (!twin.Equals(property, StringComparison.OrdinalIgnoreCase)
                    && style.GetEchoed(twin) is { } fromTwin)
                    return Acrux.Core.Css.Resolver.CssPropertyTraits
                        .LegacyComputedText(property, fromTwin);
            }
            if (written == null || Acrux.Core.Css.Resolver.CssPropertyTraits.IsLegacyComputedInitial(property))
            {
                var initial = Acrux.Core.Css.Resolver.CssPropertyTraits.LegacyDeclaredOnlyInitial(property);
                // 'currentcolor' in that table is a sentinel, not an answer: the property paints
                // with the text colour, so the computed surface says the colour it means.
                if (initial is null) return null;
                if (initial.Equals("currentcolor", StringComparison.OrdinalIgnoreCase))
                    return ColorText(style.Color);
                // The same sentinel inside a multi-part initial: '0px currentcolor' is the pair the
                // text stroke answers, and only its colour half names the text (measured: an
                // untouched box computes '0px rgb(9, 9, 9)').
                return System.Text.RegularExpressions.Regex.Replace(initial, "currentcolor",
                    _ => ColorText(style.Color),
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            }
            return Acrux.Core.Css.Resolver.CssPropertyTraits.LegacyComputedText(property, written);
        }

        // A prefixed name is an alias of the property it is spelled without the prefix for, and
        // a reference engine answers it: 'getComputedStyle(el).getPropertyValue("-webkit-transform")'
        // gives the transform. Only a name this serializer has no case of its own for falls
        // through, so a prefix that means something else keeps its own spelling.
        var canonical = CssPropertyName.FromString(property);
        if (canonical.Id == CssPropertyId.Invalid || canonical.Id == CssPropertyId.Variable) return null;
        var dashed = Acrux.Core.Css.Properties.CssPropertyIdExtensions.BehaviourName(
            canonical.ToCssString());
        return ValueOf(style, dashed)
            ?? (includeShorthands ? ShorthandValueOf(style, dashed) : null);
    }

    /// <summary>The value of a property spelled by its canonical dashed name.</summary>
    private static string? ValueOf(ComputedStyle style, string property)
    {
        switch (property)
        {
            // ------------------------------------------------------- colors
            case "color": return ColorText(style.Color);
            case "background-color": return style.BackgroundColor.HasValue
                    ? ColorText(style.BackgroundColor.Value)
                    // The initial value is 'transparent', which the reference engine prints in
                    // its rgba() form (measured), never as the keyword.
                    : ColorText(new SkiaSharp.SKColor(0, 0, 0, 0));
            case "border-top-color": return ColorText(style.BorderTopColor);
            case "border-right-color": return ColorText(style.BorderRightColor);
            case "border-bottom-color": return ColorText(style.BorderBottomColor);
            case "border-left-color": return ColorText(style.BorderLeftColor);
            case "outline-color": return ColorText(style.OutlineColor);
            // 'caret-color: auto' has no colour of its own: the caret is drawn in the text
            // colour, and that is what the computed value reports (measured: a box whose
            // 'color' is rgb(1, 2, 3) answers 'rgb(1, 2, 3)' for 'caret-color' while the page
            // never mentioned the caret).
            case "caret-color": return ColorText(style.CaretColor ?? style.Color);
            case "accent-color": return style.AccentColor.HasValue ? ColorText(style.AccentColor.Value) : "auto";
            // 'currentcolor' is a specified value, not a computed one: every color property that
            // defaults to the text color reports the color it resolved to (measured), and
            // 'column-rule-color' is one of them.
            case "column-rule-color": return style.ColumnRuleColor.HasValue
                    ? ColorText(style.ColumnRuleColor.Value) : ColorText(style.Color);
            // 'auto' has no computed color of its own; a reference engine reports it
            // as the element's resolved 'color', and that is also what an animation
            // must interpolate from.
            case "text-decoration-color": return ColorText(style.ResolvedTextDecorationColor);
            case "text-emphasis-color":
                return string.Equals(style.TextEmphasisColor, "currentcolor", StringComparison.OrdinalIgnoreCase)
                    ? ColorText(style.Color)
                    : ResolveColorText(style.TextEmphasisColor, style.Color);

            // -------------------------------------------------------- sizes
            // A box size is clamped at computed-value time: nothing narrower than nothing is
            // still zero wide, and a negative used value prints as one (CSS 2.1 §10.4).
            case "width": return style.ComputedSizeCss(style.Width, cut: true);
            case "height": return style.ComputedSizeCss(style.Height, cut: true);
            // The logical sizing pair answers with the physical side the writing mode selects
            // (CSS Logical 1 §4.2) — the inline axis is the writing mode's inline direction and the
            // block axis its block direction. In the horizontal modes this engine lays out those are
            // width and height, but a vertical writing mode swaps them (measured: 'writing-mode:
            // vertical-rl' with 'width:60px;height:30px' has inline-size 30px and block-size 60px).
            case "inline-size": return VerticalWriting(style)
                ? style.ComputedSizeCss(style.Height, cut: true)
                : style.ComputedSizeCss(style.Width, cut: true);
            case "block-size": return VerticalWriting(style)
                ? style.ComputedSizeCss(style.Width, cut: true)
                : style.ComputedSizeCss(style.Height, cut: true);
            case "min-inline-size": return MinLengthText(style,
                VerticalWriting(style) ? style.MinHeight : style.MinWidth, cut: true);
            case "min-block-size": return MinLengthText(style,
                VerticalWriting(style) ? style.MinWidth : style.MinHeight, cut: true);
            case "max-inline-size": return VerticalWriting(style)
                ? LengthText(style, style.MaxHeight) : LengthText(style, style.MaxWidth);
            case "max-block-size": return VerticalWriting(style)
                ? LengthText(style, style.MaxWidth) : LengthText(style, style.MaxHeight);
            case "min-width": return MinLengthText(style, style.MinWidth, cut: true);
            case "max-width": return style.MaxWidth != null ? LengthText(style, style.MaxWidth) : "none";
            case "min-height": return MinLengthText(style, style.MinHeight, cut: true);
            // A maximum is never the keyword 'auto' on the computed surface: its initial is 'none',
            // and a call the engine cannot price (a calc-size() whose size only the layout knows)
            // falls back to that rather than printing a word the property does not take (measured:
            // 'max-height: calc-size(auto, size + 1em)' computes 'none').
            case "max-height": return style.MaxHeight != null
                ? AutoTextAsNone(LengthText(style, style.MaxHeight)) : "none";

            case "top": return LengthText(style, style.Top, cut: true);
            case "right": return LengthText(style, style.Right, cut: true);
            case "bottom": return LengthText(style, style.Bottom, cut: true);
            case "left": return LengthText(style, style.Left, cut: true);

            // The logical inset longhands read back the physical side the cascade put them on
            // (CSS Logical Properties 1 §4): 'inset-block-start' is the top edge, and
            // 'inset-inline-start' is the left or right edge that 'direction' chose — the same
            // side ApplyInlineInset wrote. Without these cases a read answers the empty string.
            case "inset-block-start": return LengthText(style, style.Top);
            case "inset-block-end": return LengthText(style, style.Bottom);
            case "inset-inline-start": return InlineSideInset(style, start: true);
            case "inset-inline-end": return InlineSideInset(style, start: false);
            // The two-sided shorthands over those longhand edges, printed the way every other
            // two-sided shorthand is: the pair merges to one value when both halves agree.
            case "inset-block":
                return Pair(Longhand(style, "inset-block-start"), Longhand(style, "inset-block-end"));
            case "inset-inline":
                return Pair(Longhand(style, "inset-inline-start"), Longhand(style, "inset-inline-end"));

            case "margin-top": return MarginText(style, style.MarginTop, cut: true);
            case "margin-right": return MarginText(style, style.MarginRight, cut: true);
            case "margin-bottom": return MarginText(style, style.MarginBottom, cut: true);
            case "margin-left": return MarginText(style, style.MarginLeft, cut: true);
            case "padding-top": return LengthText(style, style.PaddingTop, cut: true);
            case "padding-right": return LengthText(style, style.PaddingRight, cut: true);
            case "padding-bottom": return LengthText(style, style.PaddingBottom, cut: true);
            case "padding-left": return LengthText(style, style.PaddingLeft, cut: true);

            // A border whose style is 'none' or 'hidden' has no width, whatever the page asked
            // for (CSS 2.1 §10.3.2 — the width is zeroed at computed-value time, which is why
            // 'border-width: 1px' on a box with no border style reads back as '0px').
            case "border-top-width": return BorderWidthText(style.BorderTopWidth, style.BorderTopStyle);
            case "border-right-width": return BorderWidthText(style.BorderRightWidth, style.BorderRightStyle);
            case "border-bottom-width": return BorderWidthText(style.BorderBottomWidth, style.BorderBottomStyle);
            case "border-left-width": return BorderWidthText(style.BorderLeftWidth, style.BorderLeftStyle);
            case "outline-width": return Px(style.OutlineWidth);
            case "outline-offset": return Px(style.OutlineOffset);

            // The logical longhands are the physical side they were applied to: this engine maps
            // them onto the sides during the cascade (CSS Logical Properties 1 §2), so a
            // 'margin-block-start' read answers with the top margin it became, and an
            // 'margin-inline-start' with the side 'direction' put it on.
            case "margin-block-start": return MarginText(style, style.MarginTop, cut: true);
            case "margin-block-end": return MarginText(style, style.MarginBottom, cut: true);
            case "margin-inline-start": return InlineSideMargin(style, start: true, cut: true);
            case "margin-inline-end": return InlineSideMargin(style, start: false, cut: true);
            case "padding-block-start": return LengthText(style, style.PaddingTop, cut: true);
            case "padding-block-end": return LengthText(style, style.PaddingBottom, cut: true);
            case "padding-inline-start": return InlineSidePadding(style, start: true, cut: true);
            case "padding-inline-end": return InlineSidePadding(style, start: false, cut: true);
            case "border-block-start-width": return BorderWidthText(style.BorderTopWidth, style.BorderTopStyle);
            case "border-block-end-width": return BorderWidthText(style.BorderBottomWidth, style.BorderBottomStyle);
            case "border-block-start-style": return style.BorderTopStyle.ToCssString();
            case "border-block-end-style": return style.BorderBottomStyle.ToCssString();
            case "border-block-start-color": return ColorText(style.BorderTopColor);
            case "border-block-end-color": return ColorText(style.BorderBottomColor);
            case "border-inline-start-width":
                return IsRtl(style) ? BorderWidthText(style.BorderRightWidth, style.BorderRightStyle)
                                    : BorderWidthText(style.BorderLeftWidth, style.BorderLeftStyle);
            case "border-inline-end-width":
                return IsRtl(style) ? BorderWidthText(style.BorderLeftWidth, style.BorderLeftStyle)
                                    : BorderWidthText(style.BorderRightWidth, style.BorderRightStyle);
            case "border-inline-start-style":
                return (IsRtl(style) ? style.BorderRightStyle : style.BorderLeftStyle).ToCssString();
            case "border-inline-end-style":
                return (IsRtl(style) ? style.BorderLeftStyle : style.BorderRightStyle).ToCssString();
            case "border-inline-start-color":
                return ColorText(IsRtl(style) ? style.BorderRightColor : style.BorderLeftColor);
            case "border-inline-end-color":
                return ColorText(IsRtl(style) ? style.BorderLeftColor : style.BorderRightColor);

            // The four logical corners are the physical corner the box's direction put them on, the
            // same mapping the cascade wrote them with (CSS Backgrounds 3 §5.3, measured:
            // 'border-end-end-radius: 1px 2px' reads back '1px 2px').
            case "border-start-start-radius": return RadiusCorner(style, 0);
            case "border-start-end-radius": return RadiusCorner(style, 1);
            case "border-end-start-radius": return RadiusCorner(style, 2);
            case "border-end-end-radius": return RadiusCorner(style, 3);
            case "border-top-left-radius": return RadiusText(style.BorderTopLeftRadius, style.BorderTopLeftRadiusY);
            case "border-top-right-radius": return RadiusText(style.BorderTopRightRadius, style.BorderTopRightRadiusY);
            case "border-bottom-right-radius": return RadiusText(style.BorderBottomRightRadius, style.BorderBottomRightRadiusY);
            case "border-bottom-left-radius": return RadiusText(style.BorderBottomLeftRadius, style.BorderBottomLeftRadiusY);

            case "flex-basis": return LengthText(style, style.FlexBasis);
            // The two flex axis properties had no computed surface at all, so a read answered the
            // empty string. 'nowrap' is one word, so it cannot come from the enum name.
            case "flex-direction": return style.FlexDirection switch
            {
                FlexDirectionType.RowReverse => "row-reverse",
                FlexDirectionType.Column => "column",
                FlexDirectionType.ColumnReverse => "column-reverse",
                _ => "row",
            };
            case "flex-wrap": return style.FlexWrap switch
            {
                FlexWrapType.Wrap => "wrap",
                FlexWrapType.WrapReverse => "wrap-reverse",
                _ => "nowrap",
            };

            // --------------------------------------------------------- text
            // The family list is the text the page wrote, resolved to a face only at paint time,
            // so the computed value is the authored list (measured: 'Arial, sans-serif'). It is
            // here rather than only in the hand-built map because a generated box reads through
            // this serializer for everything the map does not carry.
            // The family list prints through the one fold the specified value uses, so a name the
            // engine assumes — which is a name, not a generic keyword — carries the quotes a name
            // of several words always gets (measured: an unstyled element answers '"Times New Roman"').
            case "font-family": return Acrux.Core.Css.CssValueText.FoldFamilyNames(style.FontFamily ?? "");
            case "font-size": return Px(style.FontSize, cut: true);
            case "font": return FontShorthandText(style);
            case "line-height":
                // 'normal' is the only keyword the computed value keeps. A multiplier is not:
                // CSS 2.1 §10.6 makes a unitless 'line-height' relative to the element's font,
                // and the reference engine reports the pixels that produces (measured, on an 11px
                // box: '1.2' reads back '13.2px', '120%' '13.2px', '2em' '22px', '0' '0px').
                return style.LineHeightIsNormal
                    ? "normal"
                    : Px(style.LineHeightPx is float lhm && style.LineHeightFromMath
                        ? (float)(System.Math.Floor(lhm * 64) / 64)
                        : (style.LineHeightPx ?? style.LineHeight * style.FontSize));
            // An authored percentage is priced only at used-value time, so both properties answer it
            // unchanged (measured: 'letter-spacing: 50%' and 'word-spacing: 50%' each compute '50%').
            // Beyond that the two differ: 'letter-spacing' calls its zero 'normal' as well as its
            // keyword (measured: 'letter-spacing: 0' and '0em' both compute 'normal'), while
            // 'word-spacing' has no keyword left in its computed value and says '0px' (measured).
            case "letter-spacing": return style.LetterSpacingPercent != 0
                    ? CssValueTokenizer.Num(style.LetterSpacingPercent) + "%"
                    : style.LetterSpacingIsNormal || style.LetterSpacing == 0 ? "normal" : Px(style.LetterSpacing);
            case "word-spacing": return style.WordSpacingPercent != 0
                    ? CssValueTokenizer.Num(style.WordSpacingPercent) + "%"
                    : style.WordSpacingIsNormal ? "0px" : Px(style.WordSpacing);
            // The computed value of 'text-indent' is the resolved length with the two flags still
            // attached, in the engine's own order (measured: '3em hanging' reads '48px hanging').
            case "text-indent": {
                // A percentage is priced against the line box only at used-value time, so the
                // computed value keeps it (measured: 'text-indent: 50%' reads '50%', not '0px').
                var indent = style.TextIndentPercent != 0
                    ? CssValueTokenizer.Num(style.TextIndentPercent * 100f) + "%"
                    : Px(style.TextIndent);
                return CssValueText.CanonicalizeTextIndent(
                    indent
                    + (style.TextIndentHanging ? " hanging" : "")
                    + (style.TextIndentEachLine ? " each-line" : ""), "text-indent") ?? indent;
            }
            // The weight the page measured, not the enum step rounded to the nearest hundred:
            // '550' computes '550' and '1.5' computes '1.5' (measured), and the number is printed
            // the way a reference engine prints one — '400', not '400.0'.
            case "font-weight": return TrimmedNumber(style.FontWeightNumber);
            case "visibility": return style.Visibility switch
            {
                VisibilityType.Hidden => "hidden",
                VisibilityType.Collapse => "collapse",
                _ => "visible",
            };

            // ------------------------------------------------ discrete words
            case "display": return style.DisplayCssText;
            case "position": return style.Position.ToCssString();
            // The logical keywords must survive the round trip: 'float: inline-start'
            // computes as 'inline-start', not as the physical side it will be used as.
            case "float": return FloatTypeText(style.Float);
            case "clear": return ClearTypeText(style.Clear);
            case "z-index": return style.ZIndex?.ToString(CultureInfo.InvariantCulture) ?? "auto";
            case "order": return style.Order.ToString(CultureInfo.InvariantCulture);
            // CSS Overflow 3 §3.3: 'clip' is a value of its own on each axis, and the printer had
            // no arm for it, so a box that did clip reported that it did not.
            // CSS Overflow 3 §3.2: the axis a page can scroll is the axis the other one forces.
            // 'overlay' is the spelling of 'auto' the engine still accepts and no longer reports,
            // and a 'visible' beside a scrolling axis computes as 'auto' — which is why
            // 'overflow: visible auto' reads back one word (all measured).
            case "overflow-x": return OverflowAxisText(style, x: true);
            case "overflow-y": return OverflowAxisText(style, x: false);
            // The logical overflow axes read the physical axis they map onto
            // (CSS Logical Properties 1): 'inline' is horizontal and 'block' vertical
            // in a horizontal writing mode, so 'overflow-inline: hidden' echoes 'hidden'.
            case "overflow-inline": return OverflowAxisText(style, x: true);
            case "overflow-block": return OverflowAxisText(style, x: false);
            // CSS 2.1 §11.1.2: the computed rect prices every side the way the rest of the
            // computed surface does — '1em' is the font of the element that wrote it (measured:
            // 'rect(1em 2em 3em 4em)' reads 'rect(16px, 32px, 48px, 64px)') — while 'auto' stays
            // the word it is, because a side on the box's own edge has no number to give.
            case "clip": return LegacyClipComputedText(style);
            // -------------------------------------------------- box alignment
            // CSS Box Alignment 3 §3: the initial value of the distribution properties is the
            // keyword 'normal', and a keyword the page wrote is what reads back — 'end' is not
            // the legacy 'flex-end' (measured). The engine's own enums fold the two together for
            // layout, so the spelling is carried beside them.
            case "align-items": return string.IsNullOrEmpty(style.AlignItemsCssText)
                ? "normal" : style.AlignItemsCssText;
            case "justify-content": return string.IsNullOrEmpty(style.JustifyContentCssText)
                ? "normal" : style.JustifyContentCssText;
            case "align-content": return string.IsNullOrWhiteSpace(style.AlignContent)
                ? "normal" : style.AlignContent;
            case "justify-items": return string.IsNullOrWhiteSpace(style.JustifyItems)
                    || style.JustifyItems == "legacy"
                ? "normal" : style.JustifyItems;
            case "align-self": return string.IsNullOrEmpty(style.AlignSelfCssText)
                ? "auto" : style.AlignSelfCssText;
            case "justify-self": return string.IsNullOrWhiteSpace(style.JustifySelf)
                ? "auto" : style.JustifySelf;
            // 'overflow-clip-margin' is a length plus the box it measures from; the length form
            // is what the reference engine prints for a plain value.
            // The border-image family answers the parts the cascade stored, in the one spelling
            // the echo prints too (CSS Backgrounds 3 §5). The shorthand says all five parts, the
            // slashes and all, which is what the reference engine prints for it (measured:
            // 'url("a.png") 3 / 1 / 0 stretch').
            case "border-image-slice": return style.BorderImageSlice;
            case "border-image-width": return style.BorderImageWidth;
            case "border-image-outset": return style.BorderImageOutset;
            case "border-image-repeat": return style.BorderImageRepeat;
            // The source is printed by the same image printer background-image uses, so a colour
            // keyword inside a gradient has already become its rgb() form (measured:
            // 'linear-gradient(red,blue)' computes 'linear-gradient(rgb(255, 0, 0), rgb(0, 0, 255))').
            case "border-image-source":
                return Css.ImageValueCanonicalizer.Canonicalize(style.BorderImageSourceText ?? "none");
            case "border-image":
                // A dropped declaration leaves the shorthand at its initial 'none'; only a source
                // the page really named turns it into the five-part expansion (measured:
                // 'border-image: fill' computes 'none').
                if (style.BorderImageSourceText == null
                    || style.BorderImageSourceText.Equals("none", StringComparison.OrdinalIgnoreCase))
                    return "none";
                return $"{Css.ImageValueCanonicalizer.Canonicalize(style.BorderImageSourceText)}"
                    + $" {style.BorderImageSlice}"
                    + $" / {style.BorderImageWidth} / {style.BorderImageOutset}"
                    + $" {style.BorderImageRepeat}";
            case "overflow-clip-margin":
                // The box and the length are one value, and the engine says a part only when it left
                // its initial: the box is 'padding-box' and the length '0px' unless the page moved
                // them (measured: 'padding-box' reads '0px', 'border-box' reads 'border-box', and
                // '10px content-box' reads 'content-box 10px' — the box first, wherever it was
                // written).
                {
                    string box = style.OverflowClipMarginBox switch
                    {
                        OverflowClipMarginBox.ContentBox => "content-box",
                        OverflowClipMarginBox.BorderBox => "border-box",
                        _ => "padding-box",
                    };
                    var margin = style.OverflowClipMargin == null
                        ? "0px" : LengthText(style, style.OverflowClipMargin);
                    bool zero = margin == "0px";
                    if (box == "padding-box") return margin;
                    return zero ? box : box + " " + margin;
                }
            // The scroll insets (CSS Scroll Snap 1 §6.1): a side the page never mentioned is the
            // initial zero, not 'auto' — 'auto' is only another spelling of that zero.
            case "scroll-margin-top": return ScrollInsetText(style, style.ScrollMarginTop);
            case "scroll-margin-right": return ScrollInsetText(style, style.ScrollMarginRight);
            case "scroll-margin-bottom": return ScrollInsetText(style, style.ScrollMarginBottom);
            case "scroll-margin-left": return ScrollInsetText(style, style.ScrollMarginLeft);
            case "scroll-padding-top": return ScrollPaddingText(style, style.ScrollPaddingTop);
            case "scroll-padding-right": return ScrollPaddingText(style, style.ScrollPaddingRight);
            case "scroll-padding-bottom": return ScrollPaddingText(style, style.ScrollPaddingBottom);
            case "scroll-padding-left": return ScrollPaddingText(style, style.ScrollPaddingLeft);
            // The logical edges of the two insets answer with the physical side the writing
            // direction put them on (CSS Logical 1 §4) — the same side SetScrollInset wrote.
            case "scroll-margin-block-start": return ScrollInsetText(style, style.ScrollMarginTop);
            case "scroll-margin-block-end": return ScrollInsetText(style, style.ScrollMarginBottom);
            case "scroll-margin-inline-start":
                return ScrollInsetText(style, style.Direction == "rtl"
                    ? style.ScrollMarginRight : style.ScrollMarginLeft);
            case "scroll-margin-inline-end":
                return ScrollInsetText(style, style.Direction == "rtl"
                    ? style.ScrollMarginLeft : style.ScrollMarginRight);
            case "scroll-padding-block-start": return ScrollPaddingText(style, style.ScrollPaddingTop);
            case "scroll-padding-block-end": return ScrollPaddingText(style, style.ScrollPaddingBottom);
            case "scroll-padding-inline-start":
                return ScrollPaddingText(style, style.Direction == "rtl"
                    ? style.ScrollPaddingRight : style.ScrollPaddingLeft);
            case "scroll-padding-inline-end":
                return ScrollPaddingText(style, style.Direction == "rtl"
                    ? style.ScrollPaddingLeft : style.ScrollPaddingRight);
            case "scroll-margin-block":
                return Pair(Longhand(style, "scroll-margin-block-start"), Longhand(style, "scroll-margin-block-end"));
            case "scroll-margin-inline":
                return Pair(Longhand(style, "scroll-margin-inline-start"), Longhand(style, "scroll-margin-inline-end"));
            // CSS Markers 1 §3: the shorthand answers what its three longhands answer together, so
            // it is one value written three times or nothing at all (measured: 'marker: none'
            // computes 'none', a box that wrote nothing computes 'none' too, 'marker: url(#m)'
            // computes the reference, and a box that had 'marker-start' taken back out of a
            // complete 'marker' computes the empty string — three longhands that no longer agree
            // leave the shorthand with no value to say). The longhands are asked through Get, not
            // ValueOf: they live in the echo table, and that table is where an untouched box is
            // given its initial and a relative address is turned into the one the image is fetched
            // at.
            case "marker":
            {
                var start = Get(style, "marker-start", true);
                var mid = Get(style, "marker-mid", true);
                var end = Get(style, "marker-end", true);
                return start == mid && mid == end ? start ?? "" : "";
            }
            case "scroll-padding-block":
                return Pair(Longhand(style, "scroll-padding-block-start"), Longhand(style, "scroll-padding-block-end"));
            case "scroll-padding-inline":
                return Pair(Longhand(style, "scroll-padding-inline-start"), Longhand(style, "scroll-padding-inline-end"));
            // The three that adjust nothing here but still answer a page: each prints what the
            // cascade kept, with the one spelling the reference engine changes ('none' is the ratio
            // it leaves the size at).
            case "text-size-adjust": return style.TextSizeAdjust is "none" ? "100%" : style.TextSizeAdjust;
            case "initial-letter": return string.IsNullOrWhiteSpace(style.InitialLetter)
                ? "normal" : style.InitialLetter;
            case "-webkit-line-break": return LegacyLineBreakText(style);
            case "caret-shape": return string.IsNullOrWhiteSpace(style.CaretShape)
                ? "auto" : style.CaretShape;
            case "text-underline-position": return UnderlinePositionText(style.TextUnderlinePosition);
            case "box-sizing": return style.BoxSizing.ToCssString();
            // A string marker is a value of 'list-style-type', and the engine says it as a string —
            // with its quotes, whichever way the page wrote them (measured: "'x'" reads '"x"').
            case "list-style-type": return string.IsNullOrEmpty(style.ListStyleTypeString)
                ? string.IsNullOrEmpty(style.ListStyleTypeName)
                    ? CssEnumFormatter.CssKeywordFromEnum(style.ListStyleType.ToString())
                    : style.ListStyleTypeName!
                : "\"" + style.ListStyleTypeString! + "\"";
            case "list-style-position": return style.ListStylePosition == ListStylePosition.Inside ? "inside" : "outside";
            case "table-layout": return style.TableLayout;
            case "caption-side": return style.CaptionSide;
            case "empty-cells": return style.EmptyCells;
            case "border-collapse": return style.BorderCollapse ? "collapse" : "separate";
            case "object-fit": return style.ObjectFit switch
            {
                ObjectFitType.Contain => "contain",
                ObjectFitType.Cover => "cover",
                ObjectFitType.None => "none",
                ObjectFitType.ScaleDown => "scale-down",
                _ => "fill",
            };
            case "mix-blend-mode": return CssEnumFormatter.CssKeywordFromEnum(style.MixBlendMode.ToString());
            case "isolation": return style.Isolation == IsolationType.Isolate ? "isolate" : "auto";
            case "image-rendering": return style.ImageRendering switch
            {
                ImageRenderingType.CrispEdges => "crisp-edges",
                ImageRenderingType.Pixelated => "pixelated",
                // Its own spelling, dashes and prefix and all (measured: the computed value repeats
                // what the page wrote, never the unprefixed word it stands for).
                ImageRenderingType.WebkitOptimizeContrast => "-webkit-optimize-contrast",
                _ => "auto",
            };
            case "pointer-events": return style.PointerEvents ?? "auto";
            case "font-synthesis": return Css.Resolver.CssPropertyApplier.FormatFontSynthesis(style.FontSynthesis);
            case "font-synthesis-weight":
                return (style.FontSynthesis & FontSynthesisType.Weight) != 0 ? "auto" : "none";
            case "font-synthesis-style":
                return (style.FontSynthesis & FontSynthesisType.Style) != 0 ? "auto" : "none";
            case "font-synthesis-small-caps":
                return (style.FontSynthesis & FontSynthesisType.SmallCaps) != 0 ? "auto" : "none";

            // ------------------------------------------------- modelled but unserialised
            // These all have a real field on ComputedStyle; they used to answer nothing at
            // all, which made a supported property look unsupported to a script. Formats
            // below follow the reference engine's serialization (measured, b225 §E).
            case "font-variant-caps": return style.FontVariantCaps;
            case "font-kerning": return style.FontKerning;
            case "font-optical-sizing": return style.FontOpticalSizing;
            // A ratio prints as the number it is and the initial prints as its own word (measured:
            // 'font-size-adjust: 0.5' computes '0.5', 'none' computes 'none', and the unset case is
            // 'none' — never the empty string the property used to answer). CSS Fonts 4 §8.6's
            // metric stands in front of it, and the metric a bare number already means is the one
            // that is not written (measured: 'ex-height 0.5' computes '0.5' while
            // 'cap-height 0.8' computes 'cap-height 0.8').
            case "font-size-adjust": return (style.FontSizeAdjustTag is { } fasTag ? fasTag + " " : "")
                + (style.FontSizeAdjust is float ratio ? CssValueTokenizer.Num(ratio) : "none");
            // 'normal' is reported as the percentage it means.
            // CSS Fonts 4 §6.3: the computed value of a stretch is the percentage the word names,
            // and a property with nothing written on it says '100%' — the initial the engine
            // measures (measured: 'ultra-condensed' computes '50%', 'semi-expanded' computes
            // '112.5%', 'normal' computes '100%' and a refused word computes '100%' too).
            case "font-stretch": return FontStretchComputed(style.FontStretch);
            case "text-rendering": return style.TextRendering;
            case "contain": return Css.Resolver.CssPropertyApplier.FormatContain(style.Contain);
            case "contain-intrinsic-size": return ContainIntrinsicSizeText(style);
            // The four axis longhands each say one axis. They store into the same two fields the
            // shorthand uses — the logical pair picking its physical axis by 'writing-mode' — but
            // they had no printer of their own, so every one of them computed the empty string
            // while the reference engine repeats the length back (measured: 'contain-intrinsic-
            // width: 55px' and 'contain-intrinsic-inline-size: 55px' both read '55px').
            case "contain-intrinsic-width": return ContainIntrinsicPhysicalText(style, width: true);
            case "contain-intrinsic-height": return ContainIntrinsicPhysicalText(style, width: false);
            case "contain-intrinsic-inline-size": return ContainIntrinsicAxisText(style, inline: true);
            case "contain-intrinsic-block-size": return ContainIntrinsicAxisText(style, inline: false);
            case "math-style": return style.MathStyle;
            case "math-shift": return style.MathShift;
            case "field-sizing": return style.FieldSizing switch
            {
                FieldSizingType.Content => "content",
                // 'fixed' is what the reference engine says for a control with nothing written on
                // it, and the draft's 'normal' means the same box (measured, both).
                _ => "fixed",
            };
            case "text-overflow": return style.TextOverflowString is { Length: > 0 } tos ? tos
                : style.TextOverflow == TextOverflowType.Ellipsis ? "ellipsis" : "clip";
            case "line-break": return style.LineBreak.ToString().ToLowerInvariant();
            case "hyphens": return style.Hyphens.ToString().ToLowerInvariant();
            // 'tab-size' keeps the form the page used: a number counts space advances and reads as
            // a number, a length is a length and reads with its unit (both measured; the initial is
            // the number 8).
            case "tab-size": return style.TabSizePx is { } tabPx
                ? Px(tabPx) : CssValueTokenizer.Num(style.TabSize);
            case "scroll-behavior": return style.ScrollBehavior.ToString().ToLowerInvariant();
            // CSS Overflow Anchoring 1 §3: the one keyword pair the property takes.
            case "overflow-anchor": return style.OverflowAnchor == OverflowAnchorType.None ? "none" : "auto";
            case "overscroll-behavior-x": return style.OverscrollBehaviorX.ToString().ToLowerInvariant();
            case "overscroll-behavior-y": return style.OverscrollBehaviorY.ToString().ToLowerInvariant();
            // The logical pair names the same two axes through the writing mode (CSS Overscroll
            // Behavior 1 §2): block is the y axis and inline the x one, which is how the cascade
            // stored them.
            case "overscroll-behavior-block": return style.OverscrollBehaviorY.ToString().ToLowerInvariant();
            case "overscroll-behavior-inline": return style.OverscrollBehaviorX.ToString().ToLowerInvariant();
            // CSS Fragmentation 3 §3.2–3.4 with the CSS 2.1 'page-break-*' aliases: the modern and
            // legacy spellings of one axis share a slot holding the modern keyword, and the legacy
            // name re-spells 'page' as 'always' and reads the empty string for a modern value it has
            // no word for (measured: 'break-after: page' → 'break-after' reads 'page', 'page-break-after'
            // reads 'always'; 'break-before: column' → 'page-break-before' reads '').
            case "break-before": return style.BreakBefore ?? "auto";
            case "break-after": return style.BreakAfter ?? "auto";
            case "break-inside": return style.BreakInside ?? "auto";
            case "page-break-before": return LegacyPageBreakText("page-break-before", style.BreakBefore);
            case "page-break-after": return LegacyPageBreakText("page-break-after", style.BreakAfter);
            case "page-break-inside": return LegacyPageBreakText("page-break-inside", style.BreakInside);
            case "-webkit-column-break-before":
                return LegacyPageBreakText("-webkit-column-break-before", style.BreakBefore);
            case "-webkit-column-break-after":
                return LegacyPageBreakText("-webkit-column-break-after", style.BreakAfter);
            case "-webkit-column-break-inside":
                return LegacyPageBreakText("-webkit-column-break-inside", style.BreakInside);
            // 'text-wrap' prints as the shorthand the page wrote: a wrapping mode is what a style
            // word alone means, so 'wrap balance' reads 'balance' while 'nowrap stable' says both
            // (measured).
            case "text-wrap": {
                var mode = style.TextWrapMode.ToString().ToLowerInvariant();
                // The enum member is 'Balanced' while the keyword is 'balance', so the words are
                // named here rather than derived from the member (see CssEnumFormatter's rule).
                var wrapStyle = style.TextWrapStyle switch {
                    TextWrapStyleType.Stable => "stable",
                    TextWrapStyleType.Balanced => "balance",
                    TextWrapStyleType.Pretty => "pretty",
                    _ => "auto",
                };
                if (wrapStyle == "auto") return mode;
                return mode == "wrap" ? wrapStyle : mode + " " + wrapStyle;
            }
            case "text-wrap-mode": return style.TextWrapMode.ToString().ToLowerInvariant();
            case "text-wrap-style": return style.TextWrapStyle switch {
                TextWrapStyleType.Stable => "stable",
                TextWrapStyleType.Balanced => "balance",
                TextWrapStyleType.Pretty => "pretty",
                _ => "auto",
            };
            case "writing-mode": return style.WritingMode switch
            {
                WritingModeType.VerticalRl => "vertical-rl",
                WritingModeType.VerticalLr => "vertical-lr",
                WritingModeType.SidewaysLr => "sideways-lr",
                WritingModeType.SidewaysRl => "sideways-rl",
                _ => "horizontal-tb",
            };
            // CSS Text 3 §11.1: the legacy alias of 'overflow-wrap', and the same computed value
            // (measured: 'word-wrap: break-word' computes 'break-word' and nothing written computes
            // 'normal').
            case "word-wrap": return OverflowWrapText(style.OverflowWrap);
            // The pair spellings of the logical borders answer with the two longhands they say,
            // folded to one word when both halves agree (measured: 'border-inline-color: red blue'
            // reads 'rgb(255, 0, 0) rgb(0, 0, 255)').
            case "border-block-color":
                return Pair(Longhand(style, "border-block-start-color"),
                            Longhand(style, "border-block-end-color"));
            case "border-inline-color":
                return Pair(Longhand(style, "border-inline-start-color"),
                            Longhand(style, "border-inline-end-color"));
            case "direction": return style.Direction;
            case "unicode-bidi": return style.UnicodeBidi;
            case "user-select": return style.UserSelect ?? "auto";
            // 'counter-reset' does not inherit (CSS Counter Styles 3 §2.2): all three CSS-wide
            // keywords resolve to the initial 'none' — 'inherit' to the parent's computed value
            // which is 'none' unless the parent explicitly reset one, 'initial' and 'unset' to
            // the property's own initial. Without this guard the keyword is stored raw and
            // echoes 'inherit 0' / 'initial 0' / 'unset 0' (measured against the reference engine
            // which computes 'none' for all three).
            case "counter-reset":
                var cr = style.CounterReset;
                if (string.IsNullOrEmpty(cr)) return "none";
                var crTrim = cr.Trim();
                if (crTrim.Equals("inherit", StringComparison.OrdinalIgnoreCase)
                    || crTrim.Equals("initial", StringComparison.OrdinalIgnoreCase)
                    || crTrim.Equals("unset", StringComparison.OrdinalIgnoreCase))
                    return "none";
                return cr;
            case "counter-increment": return string.IsNullOrEmpty(style.CounterIncrement) ? "none" : style.CounterIncrement;
            case "quotes": return style.Quotes;
            case "mask-image": return Css.ImageValueCanonicalizer.Canonicalize(
                string.IsNullOrEmpty(style.MaskImage) ? (style.Mask ?? "none") : style.MaskImage);
            case "mask-size": return MaskLayerList(style, style.MaskSizeLayers, style.MaskSize, "auto", null);
            // 'mask-position' is stored as authored; the reference engine resolves the
            // keywords to their percentage of the positioning area (measured: 'right bottom'
            // serializes as '100% 100%', 'center' as '50% 50%'), and an omitted y is 'center'.
                        case "mask-position": return MaskLayerList(style, style.MaskPositionLayers, style.MaskPosition, "0% 0%", Css.MaskKeywordSerializer.Position);
            // 'mask-repeat' collapses two identical axes to one keyword ('round round' → 'round').
                        case "mask-repeat": return MaskLayerList(style, style.MaskRepeatLayers, style.MaskRepeat, "repeat", Css.MaskKeywordSerializer.Repeat);
                        case "mask-clip": return MaskLayerList(style, style.MaskClipLayers, style.MaskClip, "border-box", null);
                        case "mask-origin": return MaskLayerList(style, style.MaskOriginLayers, style.MaskOrigin, "border-box", null);
                        case "mask-mode": return MaskLayerList(style, style.MaskModeLayers, style.MaskMode, "match-source", null);
                        case "mask-composite": return MaskLayerList(style, style.MaskCompositeLayers, style.MaskComposite, "add", null);
            // The four prefixed spellings the reference engine still reads keep their own spelling in
            // the style attribute and answer the modern keyword on the computed surface (measured:
            // 'cursor: -webkit-grab' echoes '-webkit-grab' and computes 'grab').
            case "cursor": return Css.CssCursorValue.LegacyFold(style.Cursor) ?? style.Cursor ?? "auto";
            case "resize": return style.Resize switch
            {
                ResizeType.Both => "both",
                ResizeType.Vertical => "vertical",
                ResizeType.Horizontal => "horizontal",
                ResizeType.Block => "block",
                ResizeType.Inline => "inline",
                _ => "none",
            };
            // The ratio of two numbers, printed as the pair it was authored with (measured:
            // '1/2' reads back as '1 / 2', '0.5' as '0.5 / 1') — not as their quotient.
            case "aspect-ratio":
                // The pair the page wrote wins over the quotient, because a quotient cannot say
                // '0 / 1' or '1 / 0' (measured: both compute as written).
                return style.AspectRatioPair
                    ?? (style.AspectRatio > 0
                        ? $"{CssValueTokenizer.Num(style.AspectRatio)} / 1"
                        : "auto");

            // -------------------------------------------------------- numbers
            case "opacity": return CssValueTokenizer.Num(style.Opacity);
            case "flex-grow": return CssValueTokenizer.Num(style.FlexGrow);
            case "flex-shrink": return CssValueTokenizer.Num(style.FlexShrink);
            // CSS Multi-column 1 §7.1: a count above 65535 is used as 65535, and the computed
            // surface says the number the layout can act on (measured: 'column-count: 2147483647'
            // computes '65535' while the specified value keeps the digits the page wrote).
            case "column-count": return style.ColumnCount > 0
                ? Math.Min(style.ColumnCount, 65535).ToString(CultureInfo.InvariantCulture) : "auto";
            // 'normal' is the initial value of both gaps and is a keyword of its own, not a
            // zero (CSS Box Alignment 3 §3.1, measured). The legacy 'grid-' spellings are the same
            // property and answer the same way (measured: 'grid-column-gap: calc(1px + 1fr)' is
            // refused and the property still reads 'normal', while 'grid-column-gap: 8px' reads
            // '8px').
            case "row-gap":
            case "grid-row-gap": return style.RowGapIsNormal ? "normal" : ClampedLengthText(style, style.RowGap);
            case "column-gap":
            case "grid-column-gap": return style.ColumnGapIsNormal ? "normal" : ClampedLengthText(style, style.ColumnGap);
            case "orphans": return style.Orphans.ToString(CultureInfo.InvariantCulture);
            case "widows": return style.Widows.ToString(CultureInfo.InvariantCulture);

            // ---------------------------------------------------- transforms
            // A transform's computed value is the matrix it applies, not the list of functions
            // (CSS Transforms 1 §6, measured: 'translate(4px,5px) rotate(30deg)' reads back as
            // 'matrix(0.866025, 0.5, -0.5, 0.866025, 4, 5)'). The origin is not part of it:
            // 'transform-origin' is a separate property, and the reference engine reports the
            // un-origin-shifted matrix here too. A list that carries a 3D function projects to
            // matrix3d() on the platform, which this engine has no text form for, so those
            // values stay as authored rather than printing a wrong 2D projection.
            case "transform": return TransformText(style.Transform);
            case "translate": return string.IsNullOrWhiteSpace(style.Translate) ? "none" : ClampLengthTerms(style.Translate!.Trim());
            case "rotate": return string.IsNullOrWhiteSpace(style.Rotate) ? "none" : style.Rotate!.Trim();
            case "scale": return string.IsNullOrWhiteSpace(style.Scale) ? "none" : style.Scale!.Trim();
            case "perspective": return string.IsNullOrWhiteSpace(style.Perspective) ? "none" : ClampLengthTerms(style.Perspective!.Trim());
            case "transform-origin": return TransformOriginText(style.TransformOrigin);
            case "perspective-origin": return TransformOriginText(style.PerspectiveOrigin);
            case "backface-visibility": return style.BackfaceVisibility ?? "visible";
            case "transform-style": return style.TransformStyle ?? "flat";
            // 'view-box' is the initial value the spec gives the property (CSS Transforms 1 §3),
            // and the box a non-SVG element's origin percentages resolve against.
            case "transform-box": return style.TransformBox ?? "view-box";

            // The grid placement properties hold the line the author named ('1', 'span 2',
            // a line name); 'auto' is what a box that was not placed sits on.
            case "grid-row-start": return style.GridRowStart ?? "auto";
            case "grid-row-end": return style.GridRowEnd ?? "auto";
            case "grid-column-start": return style.GridColumnStart ?? "auto";
            case "grid-column-end": return style.GridColumnEnd ?? "auto";

            // --------------------------------------------------- backgrounds
            // Every geometry longhand takes one entry per background layer, and the reference
            // engine prints the whole list (measured: 'background: url(a) 10px 20px, url(b)'
            // reads back as '10px 20px, 0% 0%' — the second layer keeps the property's initial
            // value rather than cycling the first one).
            case "background-position":
                return BackgroundPositionText(style);
            // The two axes have longhands of their own (CSS Backgrounds 3 §4.1.1.1); each reports
            // its own list, which the position shorthand fills from its two halves.
            case "background-position-x": return BackgroundAxisText(style, horizontal: true);
            case "background-position-y": return BackgroundAxisText(style, horizontal: false);
            case "background-size":
                return CycleListText(style.BackgroundSizeLayers, BackgroundSizeText(style), SizeLayerText,
                    BackgroundLayerCount(style));
            case "background-repeat":
                return CycleListText(style.BackgroundRepeatLayers,
                    CssEnumFormatter.CssKeywordFromEnum(style.BackgroundRepeat.ToString()), RepeatLayerText,
                    BackgroundLayerCount(style));
            case "background-attachment":
                return CycleListText(style.BackgroundAttachmentLayers,
                    AttachmentText(style.BackgroundAttachment), AttachmentText,
                    BackgroundLayerCount(style));
            case "background-clip":
                return CycleListText(style.BackgroundClipLayers, style.BackgroundClip, one => one,
                    BackgroundLayerCount(style));
            case "background-origin":
                return CycleListText(style.BackgroundOriginLayers, style.BackgroundOrigin, one => one,
                    BackgroundLayerCount(style));
            // CSS Compositing 1 §3: the field and the applier were both there and the computed case
            // was not, so a blend the page asked for read back as the empty string.
            case "background-blend-mode":
                return CssEnumFormatter.CssKeywordFromEnum(style.BackgroundBlendMode.ToString());
            // The whole list, colours canonicalised: reporting only the first layer made a
            // multi-layer background look like a single-image one to any script reading it.
            case "background-image": return Css.ImageValueCanonicalizer.Canonicalize(
                style.BackgroundImage is { Count: > 0 } ? string.Join(", ", style.BackgroundImage) : "none");
            // A filter list is printed as the grammar reads it, not as the page typed it: one
            // invalid function leaves the property at its initial 'none', a length has lost the
            // font it was relative to, and a drop-shadow carries its colour first (CSS Filters 1
            // §29.1, measured — see CssFilterValue).
            case "filter": return CssFilterValue.ComputedText(style.Filter, style);
            case "backdrop-filter": return CssFilterValue.ComputedText(style.BackdropFilter, style);
            // The shape the box is clipped to, said the way the computed surface says a shape: an
            // 'xywh()' becomes the insets it leaves (CSS Shapes 1 §4.6, measured — and the same
            // conversion 'offset-path' and 'object-view-box' already make).
            case "clip-path": return string.IsNullOrWhiteSpace(style.ClipPath) ? "none"
                : Acrux.Core.Css.Resolver.EchoedProperties.OffsetPathComputed(style.ClipPath!, style);
            case "box-shadow": return BoxShadowText(style);
            case "text-shadow": return TextShadowText(style);

            // ------------------------------------------------------ borders
            case "outline-style": return style.OutlineStyleIsAuto ? "auto" : style.OutlineStyle.ToCssString();
            case "border-top-style": return style.BorderTopStyle.ToCssString();
            case "border-right-style": return style.BorderRightStyle.ToCssString();
            case "border-bottom-style": return style.BorderBottomStyle.ToCssString();
            case "border-left-style": return style.BorderLeftStyle.ToCssString();
            case "column-rule-style": return style.ColumnRuleStyle.ToCssString();
            case "column-rule-width": return Px(style.ColumnRuleWidth);
            // The line painter reads 'text-decoration-skip-ink', so it is not one of the echoed
            // properties: the engine keeps the keyword it parsed and prints that same word back
            // (measured: 'all' is a value of its own, not a spelling of 'auto').
            case "text-decoration-skip-ink": return style.TextDecorationSkipInk switch
            {
                Acrux.Core.Dom.TextDecorationSkipInkType.None => "none",
                Acrux.Core.Dom.TextDecorationSkipInkType.All => "all",
                _ => "auto",
            };
            case "text-decoration-style": return style.TextDecorationStyle switch
            {
                TextDecorationStyleType.Double => "double",
                TextDecorationStyleType.Dotted => "dotted",
                TextDecorationStyleType.Dashed => "dashed",
                TextDecorationStyleType.Wavy => "wavy",
                _ => "solid",
            };
            case "text-decoration-line": return TextDecorationLineText(style.TextDecorationLine);
            case "text-decoration-thickness":
                // 'from-font' is a value of its own on the computed surface (measured), 'auto' reads
                // 'auto', a length resolves, but a percentage is kept as the percentage the page
                // wrote (measured: '10%' computes '10%').
                return style.TextDecorationThicknessFromFont ? "from-font"
                    : float.IsNaN(style.TextDecorationThickness) ? "auto"
                    : style.TextDecorationThicknessPercent != 0
                        ? CssValueTokenizer.Num(style.TextDecorationThicknessPercent) + "%"
                        : Px(style.TextDecorationThickness);
            case "text-underline-offset":
                // The percentage is kept the way the thickness keeps its own (measured: '50%'
                // computes '50%'), and 'auto' is the initial.
                return style.TextUnderlineOffsetIsAuto ? "auto"
                    : style.TextUnderlineOffsetPercent != 0
                        ? CssValueTokenizer.Num(style.TextUnderlineOffsetPercent) + "%"
                        : Px(style.TextUnderlineOffset);
            // CSS Inline 3 §3.1: one of three keywords, 'auto' the initial (measured).
            case "baseline-source": return style.BaselineSource;
            // 'filled' is the initial shape style, and the reference engine leaves it out of the
            // computed value (measured: 'text-emphasis: filled circle' reads back as 'circle').
            case "text-emphasis-style": return TextEmphasisStyleText(style.TextEmphasisStyle);
            case "text-emphasis-position": return EmphasisPositionText(style.TextEmphasisPosition);
            // The computed value of 'will-change' keeps the page's identifiers but folds the list
            // the way the reference engine prints it: identifiers comma-separated with no spaces
            // (measured: 'will-change: transform,opacity' reads back 'transform,opacity' and
            // 'transform, opacity' — written with a space — reads back the same, so the separator
            // the page used is not carried through). A single keyword or 'auto' is left as it is.
            case "will-change": return WillChangeComputedText(style.WillChange);
            // The computed value of 'content' is the list the page wrote, with the substitutions
            // the property owns already made (see CssFunctionEvaluator.EvaluateForContent). A lone
            // 'none' is left as it is here: whether it stands for a generated box that draws
            // nothing or for an element, whose 'content' the reference engine reports as
            // 'normal', is decided by the surface that knows which of the two it is reading.
            case "content": return ContentComputedText(style.Content);

            // ------------------------------------------------ time-controlled
            // The transition and animation longhands are carried as the declaration text
            // they were written with, so the initial values have to be spelled out here:
            // a computed style is a full snapshot and reports every longhand (CSSOM).
            case "transition-property": return ListOr(style.TransitionProperty, "all");
            case "transition-duration": return TimeListOr(style.TransitionDuration, "0s", nonNegative: true);
            case "transition-delay": return TimeListOr(style.TransitionDelay, "0s");
            case "transition-timing-function": return StepTimingWords(style.TransitionTimingFunction);
            case "animation-name": return ListOr(style.AnimationName, "none");
            // CSS Animations 1 §3 with Scroll-driven Animations 1: an 'auto' duration is the length
            // the timeline would run for, and with no timeline that is nothing — the longhand says
            // the seconds, the shorthand below still knows the page said 'auto' (measured:
            // 'animation-duration: auto' computes '0s').
            case "animation-duration": return TimeListOr(style.AnimationDuration, "0s",
                nonNegative: true).Equals("auto", StringComparison.OrdinalIgnoreCase)
                ? string.Join(", ", List(style.AnimationDuration).Select(t =>
                    t.Equals("auto", StringComparison.OrdinalIgnoreCase) ? "0s" : t))
                : TimeListOr(style.AnimationDuration, "0s", nonNegative: true);
            case "animation-timing-function": return StepTimingWords(style.AnimationTimingFunction);
            case "animation-delay": return TimeListOr(style.AnimationDelay, "0s");
            case "animation-iteration-count": return ListOr(style.AnimationIterationCount, "1");
            case "animation-direction": return ListOr(style.AnimationDirection, "normal");
            case "animation-fill-mode": return ListOr(style.AnimationFillMode, "none");
            case "animation-play-state": return ListOr(style.AnimationPlayState, "running");

            // ---------------------------------------------------- the rest of the
            // longhands the cascade models but this list had not reached. Each one reads
            // a real field, so a script asking for it gets the value the engine actually
            // uses rather than the empty string.
            case "text-transform": return style.TextTransform;
            // CSS Text 4 §1: the shorthand answers the word its two axes say together, and the two
            // pairs no single word holds answer those two words — 'pre' is not the computed value of
            // 'white-space: nowrap preserve-breaks', which reads 'preserve-breaks nowrap' (measured).
            case "white-space": return style.WhiteSpaceCssText;
            case "text-align-last": return CssEnumFormatter.CssKeywordFromEnum(style.TextAlignLast.ToString());
            case "vertical-align":
                // A length resolves at computed-value time, a percentage stays a percentage
                // (measured: 'vertical-align: 1em' at a 12px font reads back '12px').
                return style.VerticalAlign switch
                {
                    VerticalAlignType.Length => Px(style.VerticalAlignOffsetPx ?? 0f),
                    VerticalAlignType.Percentage => $"{CssValueTokenizer.Num((style.VerticalAlignOffsetPx ?? 0f) * 100f)}%",
                    _ => CssEnumFormatter.CssKeywordFromEnum(style.VerticalAlign.ToString()),
                };
            case "white-space-collapse": return CssEnumFormatter.CssKeywordFromEnum(style.WhiteSpaceCollapse.ToString());
            case "box-decoration-break": return CssEnumFormatter.CssKeywordFromEnum(style.BoxDecorationBreak.ToString());
            case "text-justify": return CssEnumFormatter.CssKeywordFromEnum(style.TextJustify.ToString());
            case "hanging-punctuation": return style.HangingPunctuation ?? "none";
            case "overscroll-behavior":
                // The two axes are one shorthand value: equal keywords collapse to one, and
                // 'overscroll-behavior-x' alone leaves the other axis at its initial 'auto'
                // (measured: 'contain auto').
                return AxisPair(
                    style.OverscrollBehaviorX.ToString().ToLowerInvariant(),
                    style.OverscrollBehaviorY.ToString().ToLowerInvariant());
            case "content-visibility": return CssEnumFormatter.CssKeywordFromEnum(style.ContentVisibility.ToString());
            case "scrollbar-width": return CssEnumFormatter.CssKeywordFromEnum(style.ScrollbarWidth.ToString());
            // The keyword family: the stored text is what the reference engine prints, and the
            // fallback is its measured initial value. 'line-clamp' and 'text-security' without a
            // prefix are not properties the reference engine declares at all, so they answer
            // nothing — the name the page used is what decides, not the value it wrote.
            case "touch-action": return style.TouchAction ?? "auto";
            case "paint-order": return style.PaintOrder ?? "normal";
            case "vector-effect": return style.VectorEffect ?? "none";
            case "shape-rendering": return style.ShapeRendering ?? "auto";
            case "color-rendering": return style.ColorRendering ?? "auto";
            case "color-interpolation": return style.ColorInterpolation ?? "srgb";
            case "color-interpolation-filters":
                return style.ColorInterpolationFilters ?? "linearrgb";
            case "image-orientation": return style.ImageOrientation ?? "from-image";
            case "text-security": return style.TextSecurity ?? "none";
            case "line-clamp":
                // The reference engine has no unprefixed 'line-clamp'; the id this engine keeps for
                // the prefixed spelling answers under the name the page wrote, which the CSSOM
                // reader has already filtered by then.
                return style.LineClamp > 0 ? style.LineClamp.ToString() : "none";
            // The one value of 'both-edges' is the pair, printed in the order the property
            // introduces them (measured: 'stable both-edges' reads back as written).
            case "scrollbar-gutter": return style.ScrollbarGutter switch
            {
                ScrollbarGutterType.Stable => "stable",
                ScrollbarGutterType.BothEdges => "stable both-edges",
                _ => "auto",
            };
            case "scrollbar-color":
                return style.ScrollbarThumbColor == null && style.ScrollbarTrackColor == null
                    ? "auto"
                    : $"{ColorOrAuto(style.ScrollbarThumbColor)} {ColorOrAuto(style.ScrollbarTrackColor)}";
            case "color-scheme": return style.ColorScheme;
            // CSS UI 4 §4.3: 'none' is the initial value, so an element with no widget reports
            // 'none'; 'auto' is the user-agent's own declaration on a control, which paints the
            // widget named next to the value (ComputedStyle.NativeThemeFamily), not a theme.
            case "appearance": return string.IsNullOrWhiteSpace(style.Appearance)
                ? "none"
                : style.Appearance;
            case "forced-color-adjust": return CssEnumFormatter.CssKeywordFromEnum(style.ForcedColorAdjust.ToString());
            case "ruby-position": return style.RubyPosition;
            case "ruby-align":
                // The two deprecated 'distribute-*-letter' spellings both compute as
                // 'space-around' (measured), which is also the initial value.
                return style.RubyAlign switch
                {
                    null or "" => "space-around",
                    "distribute-letter" or "distribute-all-letter" => "space-around",
                    _ => style.RubyAlign,
                };
            case "font-variant": return FontVariantComputedText(style);
            // Both tag lists are said in tag order on this surface, with the last of a repeated tag
            // winning (CSS Fonts 4 §8.6/§10.1, measured) — the same helper the specified value reads.
            case "font-variation-settings":
                return Acrux.Core.Css.CssValueGrammar.CanonicalTagList(
                    style.FontVariationSettings ?? "normal", integerValues: false, inTagOrder: true)
                    ?? style.FontVariationSettings ?? "normal";
            case "font-feature-settings":
                return Acrux.Core.Css.CssValueGrammar.CanonicalTagList(
                    style.FontFeatureSettings ?? "normal", integerValues: true, inTagOrder: true)
                    ?? style.FontFeatureSettings ?? "normal";
            // 'hyphenate-character' is 'auto' or a <string>, and a string is printed as one:
            // the engine keeps the characters, the CSSOM has to show the quotes (CSS Text 4 §5.1).
            case "hyphenate-character": return style.HyphenateCharacter == "auto"
                ? "auto"
                : QuotedText(style.HyphenateCharacter);
            case "counter-set": return style.CounterSet;
            case "column-width": return ClampedLengthText(style, style.ColumnWidth);
            case "column-fill": return style.ColumnFill;
            case "column-span": return style.ColumnSpanAll ? "all" : "none";
            // The cascade stores the bare address (that is what the marker painter looks up), so it
            // is wrapped back into url() before the shared image printer absolutises it — the same
            // spelling the background and the mask use (measured: 'url(a.png)' computes
            // 'url("file:///…/a.png")', not the bare path).
            case "list-style-image": return Css.ImageValueCanonicalizer.Canonicalize(
                string.IsNullOrWhiteSpace(style.ListStyleImage)
                || style.ListStyleImage!.Equals("none", StringComparison.OrdinalIgnoreCase)
                    ? "none"
                    : style.ListStyleImage!.Contains('(')
                        ? style.ListStyleImage!
                        : "url(\"" + style.ListStyleImage + "\")");
            case "object-position":
                return $"{ObjectPositionText(style.ObjectPositionX)} {ObjectPositionText(style.ObjectPositionY)}";
            case "grid-auto-flow":
                // 'row' is the initial row direction, so 'dense' alone already says
                // 'row dense' (measured: 'grid-auto-flow: row dense' reads back 'dense').
                return style.GridAutoFlow switch
                {
                    GridAutoFlowType.Column => "column",
                    GridAutoFlowType.Dense => "dense",
                    GridAutoFlowType.ColumnDense => "column dense",
                    _ => "row",
                };
            case "grid-auto-columns": return TrackListText(style.GridAutoColumns ?? "auto");
            case "grid-auto-rows": return TrackListText(style.GridAutoRows ?? "auto");
            case "grid-template-areas": return style.GridTemplateAreas ?? "none";
            // A track list reads back the sizes LAYOUT gave the tracks, not the list the author
            // wrote: 'grid-template-columns: 1fr 2fr' in a 100px grid is '33.3281px 66.6719px'
            // (measured). Only where there are no tracks to report — a box that is not a grid, or
            // one the algorithm never sized — does the authored list stand, and 'none' when that
            // list is empty.
            case "grid-template-columns": return GridTrackListText(style.GridTemplateColumns, style.GridUsedColumnSizes);
            case "grid-template-rows": return GridTrackListText(style.GridTemplateRows, style.GridUsedRowSizes);
            case "border-spacing":
                // Two equal axes collapse to one keyword, and the UA default is the CSS 2.1
                // 2px (measured: 'border-spacing: 5px 5px' reads back '5px').
                return style.BorderRowSpacing is null || Almost(style.BorderSpacing, style.BorderRowSpacing.Value)
                    ? Px(style.BorderSpacing)
                    : $"{Px(style.BorderSpacing)} {Px(style.BorderRowSpacing.Value)}";
            // The same two fields under the legacy longhand names the shorthand enumerates as, which
            // a page reads on their own (measured: a table whose sheet says 'border-spacing: 2px 3px'
            // answers '-webkit-border-horizontal-spacing' with '2px' and the vertical with '3px').
            case "-webkit-border-horizontal-spacing": return Px(style.BorderSpacing);
            case "-webkit-border-vertical-spacing": return Px(style.UsedBorderRowSpacing);
            case "zoom": return CssValueTokenizer.Num(style.Zoom);
        }

        return null;
    }

    private static bool Almost(float a, float b) => Math.Abs(a - b) < 0.001f;

    /// <summary>A track whose minimum is <c>auto</c> and whose maximum is a share of the free space
    /// has nothing to say beyond that share: CSS Grid 1 §7.2.3 stores one sizing function for it and
    /// the reference engine prints that one (measured: 'grid-template-rows: minmax(auto, 1fr)'
    /// computes '1fr' and 'repeat(2, minmax(auto, 1fr))' computes 'repeat(2, 1fr)'). Every other
    /// minimum-and-maximum pair keeps both sides — 'minmax(auto, auto)', 'minmax(auto, 50%)' and
    /// 'minmax(auto, max-content)' each read back as two arguments (all measured) — and a breadth
    /// that came out below zero keeps nothing of it (measured: 'minmax(calc(-1px), auto)' computes
    /// 'minmax(0px, auto)'). Split at the top level so a nested comma inside calc() is not a
    /// separator.</summary>
    private static string TrackListText(string authored)
    {
        var tracks = SplitTrackTokensWithNames(authored);
        if (tracks.Count == 0) return authored;
        var changed = false;
        for (int i = 0; i < tracks.Count; i++)
        {
            var rewritten = RewriteTrackToken(tracks[i].Trim());
            if (rewritten == tracks[i].Trim()) continue;
            tracks[i] = rewritten;
            changed = true;
        }
        return changed ? string.Join(" ", tracks) : authored;
    }

    /// <summary>One item of a track list: a 'minmax()' of its own, or the 'repeat()' that carries a
    /// list of them.</summary>
    private static string RewriteTrackToken(string token)
    {
        if (token.StartsWith("repeat(", StringComparison.OrdinalIgnoreCase))
        {
            int close = token.LastIndexOf(')');
            if (close < 0) return token;
            var args = SplitTopLevelOutside(token[7..close], ',');
            if (args.Count != 2) return token;
            var count = args[0].Trim();
            // The second argument keeps the space the page wrote after the comma, so it is trimmed
            // before it is compared and before it is written back: 'repeat(2, 1fr)' would otherwise
            // compute as 'repeat(2,  1fr)' with the authored space still in front of the tracks.
            var list = args[1].Trim();
            var inner = TrackListText(list);
            return inner == list
                ? token
                : $"repeat({count}, {inner})";
        }
        return RewriteMinMax(token);
    }

    /// <summary>'minmax(MIN, MAX)' as a computed value: the flexible maximum absorbs an 'auto'
    /// minimum, and each side is clamped at zero (see <see cref="TrackListText"/>).</summary>
    private static string RewriteMinMax(string token)
    {
        if (!token.StartsWith("minmax(", StringComparison.OrdinalIgnoreCase)) return token;
        int close = token.LastIndexOf(')');
        if (close < 0) return token;
        var args = SplitTopLevelOutside(token[7..close], ',');
        if (args.Count != 2) return token;
        var min = args[0].Trim();
        var max = args[1].Trim();
        if (min.Equals("auto", StringComparison.OrdinalIgnoreCase) && IsFlexBreadth(max)) return max;
        return $"minmax({ClampTrackBreadth(min)}, {ClampTrackBreadth(max)})";
    }

    /// <summary>A share of the free space, which is the only maximum that makes an 'auto' minimum
    /// disappear (CSS Grid 1 §7.2.3: the track is flexible, so its minimum is the flex's own base
    /// size).</summary>
    private static bool IsFlexBreadth(string token) =>
        token.EndsWith("fr", StringComparison.OrdinalIgnoreCase)
        && Acrux.Core.Dom.Animations.CssValueTokenizer.TrySplitUnit(token, out _, out var unit)
        && unit.Equals("fr", StringComparison.OrdinalIgnoreCase);

    /// <summary>The range a track's breadth is written in: a track has no negative size, so an
    /// expression that worked out below zero is a track of nothing (measured: 'grid-auto-rows:
    /// minmax(calc(-1px), auto)' computes 'minmax(0px, auto)'). A breadth that still carries a
    /// percentage is not priced yet and keeps its sign.</summary>
    private static string ClampTrackBreadth(string token) =>
        token.StartsWith("-", StringComparison.Ordinal) ? "0px" : token;

    /// <summary>The comma-separated parts of a function's argument list, ignoring commas that sit
    /// inside a nested function or a bracketed line-name group.</summary>
    private static List<string> SplitTopLevelOutside(string text, char separator)
    {
        var parts = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '(' or '[') depth++;
            else if (c is ')' or ']') { if (depth > 0) depth--; }
            else if (c == separator && depth == 0)
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
        }
        parts.Add(text[start..]);
        return parts;
    }

    /// <summary>Two axis keywords sharing one shorthand value: equal axes are written once
    /// (CSS Overscroll Behavior 1 §3, measured: 'contain' for both, 'contain auto' when only
    /// the x axis was declared).</summary>
    private static string AxisPair(string x, string y) => x == y ? x : $"{x} {y}";

    /// <summary>'contain-intrinsic-size' as a computed value: every axis carries its own
    /// 'auto', and 'content-visibility: auto' gives that keyword to a bare size too (CSS
    /// Containment 2 §3.1, measured: the same '33px 44px' reads back 'auto 33px auto 44px' once
    /// content-visibility is auto, and '33px 44px' while it is visible). Equal axes are said once.</summary>
    private static string ContainIntrinsicSizeText(ComputedStyle style)
    {
        // The shorthand prints its PHYSICAL pair, not its logical one: measured under
        // 'writing-mode: vertical-rl', a box whose 'contain-intrinsic-inline-size' is 55px says
        // 'none 55px' — the width first, the height second, whichever axis they are to the page.
        var inlineAxis = ContainIntrinsicParts(style, width: true);
        var blockAxis = ContainIntrinsicParts(style, width: false);
        // The 'auto' a page writes in front of the pair says BOTH axes, and the computed surface
        // says it once for the pair rather than once per axis: 'contain-intrinsic-size: auto 100px
        // 200px' computes 'auto 100px 200px' (measured), while the two axes that agree still
        // collapse to the one thing they say ('auto 100px', 'none', 'auto none').
        if (inlineAxis.HasAuto && blockAxis.HasAuto)
            return inlineAxis.Size == blockAxis.Size
                ? "auto " + inlineAxis.Size
                : "auto " + inlineAxis.Size + " " + blockAxis.Size;
        var inlineText = SayAxis(inlineAxis);
        var blockText = SayAxis(blockAxis);
        return inlineText == blockText ? inlineText : inlineText + " " + blockText;
    }

    private static string SayAxis((bool HasAuto, string Size) axis) =>
        axis.HasAuto ? "auto " + axis.Size : axis.Size;

    private static (bool HasAuto, string Size) ContainIntrinsicParts(ComputedStyle style, bool width)
    {
        var size = width ? style.ContainIntrinsicWidth : style.ContainIntrinsicHeight;
        var hasAuto = (width ? style.ContainIntrinsicWidthIsAuto : style.ContainIntrinsicHeightIsAuto)
            || style.ContentVisibility == ContentVisibilityType.Auto;
        return (hasAuto, size == null ? "none" : style.ComputedLengthCss(size));
    }

    /// <summary>One axis of the 'contain-intrinsic' pair, named by the page's own writing mode.
    /// The LOGICAL pair resolves through 'writing-mode' exactly as the applier did when it stored
    /// the value; the PHYSICAL pair must not, or 'contain-intrinsic-width' of a vertical box would
    /// print the block axis (measured: a vertical box with 'contain-intrinsic-inline-size: 55px'
    /// says width 'none' and height '55px').</summary>
    private static string ContainIntrinsicAxisText(ComputedStyle style, bool inline)
    {
        bool vertical = style.WritingMode.IsVertical();
        return ContainIntrinsicPhysicalText(style, width: inline != vertical);
    }

    private static string ContainIntrinsicPhysicalText(ComputedStyle style, bool width)
    {
        var size = width ? style.ContainIntrinsicWidth : style.ContainIntrinsicHeight;
        bool hasAuto = width ? style.ContainIntrinsicWidthIsAuto : style.ContainIntrinsicHeightIsAuto;
        if (size == null) return hasAuto ? "auto none" : "none";
        return (hasAuto || style.ContentVisibility == ContentVisibilityType.Auto ? "auto " : "")
            + style.ComputedLengthCss(size);
    }

    /// <summary>A declaration list the way the computed value spells it: every item, separated
    /// by ', ' (measured: two transitions answer 'color, width' and '1s, 3s'), or |fallback|
    /// when the cascade never reached the property. Splitting at top level keeps a function
    /// like 'cubic-bezier(.1,.2,.3,.4)' in one piece.</summary>
    /// <summary>A list of times on the computed surface, each one spelled in seconds. CSS Values 4
    /// §6.6 gives a time the unit 's' and the unit 'ms' and the computed value answers the larger of
    /// the two, so '500ms' reads back '0.5s' while '1.001s' keeps its own number (measured, both). A
    /// math function is printed as the engine folded it — its text already says seconds.</summary>
    private static string TimeListOr(string? value, string fallback, bool nonNegative = false)
    {
        var list = ListOr(value, fallback);
        var items = Css.MaskLayerParser.SplitTopLevel(list, ',');
        var kept = new List<string>(items.Count);
        foreach (var item in items)
        {
            var text = item.Trim();
            if (text.Length == 0) continue;
            if (!CssValueTokenizer.TrySplitUnit(text, out var number, out var unit))
            {
                kept.Add(text);
                continue;
            }
            // A computed time is always printed in seconds; a duration is additionally floored
            // at zero, so 'calc(-1s)' reads '0s' here while a delay keeps '-1s' (measured).
            double seconds = unit.Equals("ms", StringComparison.OrdinalIgnoreCase) ? number / 1000.0 : number;
            if (nonNegative && seconds < 0) seconds = 0;
            kept.Add(CssValueTokenizer.Num(seconds) + "s");
        }
        return kept.Count > 0 ? string.Join(", ", kept) : fallback;
    }

    private static string ListOr(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        var items = Css.MaskLayerParser.SplitTopLevel(value, ',');
        var kept = new List<string>(items.Count);
        foreach (var item in items)
        {
            var text = item.Trim();
            if (text.Length > 0) kept.Add(text);
        }
        return kept.Count > 0 ? string.Join(", ", kept) : fallback;
    }

    /// <summary>CSS Easing 1 §3: the two step keywords a page may write name the one-step function
    /// they stand for, and the computed value answers the function — 'step-start' computes
    /// 'steps(1, start)' and 'step-end' computes 'steps(1)', with the direction the function
    /// assumes left off (measured, both). The specified value keeps the keyword the page wrote, so
    /// this belongs to the computed surface and to no printer beside it.</summary>
    private static string StepTimingWords(string? value)
    {
        var items = List(value);
        if (items.Count == 0) return "ease";
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Equals("step-start", StringComparison.OrdinalIgnoreCase))
                items[i] = "steps(1, start)";
            else if (items[i].Equals("step-end", StringComparison.OrdinalIgnoreCase))
                items[i] = "steps(1)";
        }
        return string.Join(", ", items);
    }

    private static string ColorOrAuto(SkiaSharp.SKColor? color) => color.HasValue ? ColorText(color.Value) : "auto";

    /// <summary>'text-underline-position' prints the vertical choice before the horizontal one
    /// ('left under' reads 'under left'); 'auto' stands alone and nothing else pairs with it.</summary>
    private static string UnderlinePositionText(Acrux.Core.Dom.TextUnderlinePositionType p)
    {
        if (p == Acrux.Core.Dom.TextUnderlinePositionType.Auto) return "auto";
        var parts = new System.Collections.Generic.List<string>(2);
        if ((p & Acrux.Core.Dom.TextUnderlinePositionType.Under) != 0) parts.Add("under");
        if ((p & Acrux.Core.Dom.TextUnderlinePositionType.FromFont) != 0) parts.Add("from-font");
        if ((p & Acrux.Core.Dom.TextUnderlinePositionType.Left) != 0) parts.Add("left");
        if ((p & Acrux.Core.Dom.TextUnderlinePositionType.Right) != 0) parts.Add("right");
        return parts.Count == 0 ? "auto" : string.Join(" ", parts);
    }

    private static string ObjectPositionText(Length? length)
    {
        if (length == null) return "50%";
        // A percentage is kept as a fraction inside the engine, so the printed form has to
        // multiply it back out: 'object-position: 25%' reads as '25%', not as '0.25%'.
        if (length is PercentLength p) return $"{CssValueTokenizer.Num(p.Value * 100f)}%";
        if (length is PixelLength px) return Px(px.Value);
        return length.ToString();
    }

    /// <summary>A &lt;string&gt; computed value, printed the way the CSSOM prints it: in double
    /// quotes, with the quotes and backslashes inside it escaped.</summary>
    private static string QuotedText(string value)
    {
        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        foreach (var c in value)
        {
            if (c is '"' or '\\') sb.Append('\\');
            sb.Append(c);
        }
        sb.Append('"');
        return sb.ToString();
    }

    private static string FloatTypeText(FloatType value) => CssFloatKeywords.ToCssString(value);

    private static string ClearTypeText(ClearType value) => CssFloatKeywords.ToCssString(value);

    private static string Px(float value, bool cut = false) =>
        (cut ? CssValueTokenizer.NumCut(CssValueTokenizer.ClampComputedPixels(value))
             : CssValueTokenizer.Num(CssValueTokenizer.ClampComputedPixels(value))) + "px";

    /// <summary>The computed text of 'content'. Adjacent quoted strings are a single string by the
    /// time the value is computed (measured: 'content: "a" "b"' reads '"ab"', and the empty string
    /// between two others disappears into them), while every other item keeps its place and the
    /// '/' alt text stays behind the slash.</summary>
    private static string ContentComputedText(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return "normal";
        var tokens = Acrux.Core.Css.Resolver.EchoedProperties.SplitContentItems(content);
        int slash = tokens.IndexOf("/");
        var list = slash < 0 ? tokens : tokens.GetRange(0, slash);
        var parts = new List<string>();
        foreach (var token in list)
        {
            if (IsQuotedContent(token) && parts.Count > 0 && IsQuotedContent(parts[^1]))
            {
                parts[^1] = "\"" + UnquoteContent(parts[^1]) + UnquoteContent(token) + "\"";
                continue;
            }
            parts.Add(token);
        }
        var text = string.Join(" ", parts);
        if (slash >= 0 && slash + 1 < tokens.Count)
            text += " / " + string.Join(" ", tokens.GetRange(slash + 1, tokens.Count - slash - 1));
        return text;
    }

    private static bool IsQuotedContent(string token) => token.Length >= 2
        && (token[0] == '"' || token[0] == '\'') && token[^1] == token[0];

    private static string UnquoteContent(string token) => token[1..^1];

    /// <summary>The computed text of a 'page-break-before' / 'page-break-after' /
    /// 'page-break-inside' alias, read from the shared slot its modern name writes: the legacy
    /// spelling of a value the modern property stores under another word, and the empty string for
    /// a value the legacy name has no word for. One table answers this for the CSSOM's specified
    /// read as well (see <see cref="LegacyBreakAlias"/>), because the two surfaces cannot be
    /// allowed to disagree about which word a name owns.</summary>
    private static string LegacyPageBreakText(string legacyName, string? canonical)
        => Acrux.Core.Css.LegacyBreakAlias.ComputedValue(legacyName, canonical) ?? string.Empty;

    /// <summary>A border width's computed value: zero while its style is 'none' or 'hidden'
    /// (CSS 2.1 §10.3.2 — the width is suppressed at computed-value time, so an authored
    /// 'border-width: 1px' on a styleless box reads back as '0px').</summary>
    private static string BorderWidthText(float width, BorderStyle style) =>
        style.IsDrawn() ? Px(width) : Px(0);

    /// <summary>The margin of the inline side 'direction' put a logical longhand on.</summary>
    private static string InlineSideMargin(ComputedStyle style, bool start, bool cut = false) =>
        MarginText(style, IsRtl(style) ? (start ? style.MarginRight : style.MarginLeft)
                                       : (start ? style.MarginLeft : style.MarginRight), cut);

    private static string InlineSidePadding(ComputedStyle style, bool start, bool cut = false) =>
        LengthText(style, IsRtl(style) ? (start ? style.PaddingRight : style.PaddingLeft)
                                       : (start ? style.PaddingLeft : style.PaddingRight), cut);

    /// <summary>The inset of the inline side 'direction' put a logical longhand on — the same
    /// side ApplyInlineInset wrote, so a read of 'inset-inline-start' answers the left edge it
    /// became in ltr and the right edge it became in rtl.</summary>
    private static string InlineSideInset(ComputedStyle style, bool start) =>
        LengthText(style, IsRtl(style) ? (start ? style.Right : style.Left)
                                       : (start ? style.Left : style.Right));

    private static bool IsRtl(ComputedStyle style) =>
        style.Direction.Equals("rtl", StringComparison.OrdinalIgnoreCase);

    /// <summary>A transform's computed value as the matrix it applies.</summary>
    internal static string TransformText(string? transform)
    {
        if (string.IsNullOrWhiteSpace(transform)) return "none";
        var operations = Acrux.Core.Css.TransformParser.Parse(transform);
        if (operations.Count == 0) return transform.Trim();
        // A computed transform is a matrix, not the list the page wrote (CSS Transforms 2 §6,
        // measured): 'scaleX(2)' reads 'matrix(2, 0, 0, 1, 0, 0)' and 'translateZ(10px)' reads
        // 'matrix3d(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 10, 1)'. Which of the two it is
        // depends on what the product SAYS rather than on what the page spelled: a list that
        // carries 'translate3d(1px, 2px, 0px)' or 'rotateZ(45deg)' is flat and prints as a
        // matrix(), while 'scaleZ(2)' is not (all measured).
        var m = Acrux.Core.Css.TransformParser.ToMatrix4(operations);
        // A matrix entry the engine multiplied its way to is printed as nothing when the product is
        // under a millionth of a unit: 'rotate(0.5turn)' is 'matrix(-1, 0, 0, -1, 0, 0)' and not
        // the -8.74228e-08 its own cosine of π produced, and 'rotate(360deg)' is 'matrix(1, 0, 0,
        // 1, 0, 0)' and not the 1.74846e-07 the accumulated sin of 2π left in the off-diagonal
        // (both measured). The rule belongs to this print alone — a number a page wrote is never
        // hidden (measured: 'opacity: 1e-30' reads '1e-30').
        string N(float value) => System.Math.Abs(value) < 1e-6 ? "0" : CssValueTokenizer.Num(value);
        // The two entries that carry a pixel distance answer with the largest pixel distance a
        // computed length can be (measured: 'translateX(2147483647px)' is
        // 'matrix(1, 0, 0, 1, 3.35544e+07, 0)'); the ratios have no such ceiling.
        string PxEntry(float value) =>
            CssValueTokenizer.Num(CssValueTokenizer.ClampComputedPixels(value));
        if (Acrux.Core.Css.TransformParser.IsFlat4(m))
            return $"matrix({N(m[0])}, {N(m[1])}, {N(m[4])}, {N(m[5])}, "
                 + $"{PxEntry(m[12])}, {PxEntry(m[13])})";
        return "matrix3d(" + string.Join(", ", m.Select(N)) + ")";
    }

    /// <summary>A transform-family value with every term already spoken in pixels folded into the
    /// range a computed length can be (measured: 'translate: 2147483647px' computes
    /// '3.35544e+07px'). A term in another unit is left as the page wrote it — pricing it here would
    /// answer a number the property's own computed surface has never said.</summary>
    private static string ClampLengthTerms(string text)
    {
        var words = text.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
        {
            var word = words[i];
            if (!word.EndsWith("px", StringComparison.OrdinalIgnoreCase)) continue;
            if (!CssValueTokenizer.TrySplitUnit(word, out var number, out _)) continue;
            if (System.Math.Abs(number) <= CssValueTokenizer.MaxComputedPixels) continue;
            words[i] = CssValueTokenizer.Num(CssValueTokenizer.ClampComputedPixels(number)) + "px";
        }
        return string.Join(" ", words);
    }

    /// <summary>The 'font' shorthand's computed value: its longhands in the shorthand's own
    /// order, with the ones that sit at their initial left out (CSS Fonts 4 §5.3, measured:
    /// 'font: bold 12px/150% "Times New Roman", Georgia' reads back as
    /// '700 12px / 18px "Times New Roman", Georgia', and a plain 'font: 12px Arial' carries no
    /// slash at all because the line-height it did not set is still 'normal').</summary>
    private static string FontShorthandText(ComputedStyle style)
    {
        // The 'font' shorthand's variant keyword only spells 'normal' or 'small-caps' (CSS Fonts 4
        // §3.1), so a font-variant-caps value it cannot spell — or a font-variant-ligatures value,
        // which the shorthand does not control at all — makes it unserializable, and the reference
        // engine answers the empty string for it then (measured: 'font-variant-caps:
        // all-small-caps' and 'font-variant-ligatures: common-ligatures' both read font as '',
        // while 'font-variant: small-caps' still reads through it as 'small-caps ...').
        var caps = style.FontVariantCaps;
        if (caps != "normal" && caps != "small-caps") return "";
        var ligatures = style.GetEchoed("font-variant-ligatures");
        if (!string.IsNullOrEmpty(ligatures) && ligatures != "normal") return "";
        var parts = new System.Collections.Generic.List<string>(8);
        if (style.FontStyleCssText != "normal") parts.Add(style.FontStyleCssText);
        if (style.FontVariantCaps != "normal") parts.Add(style.FontVariantCaps);
        if ((int)style.FontWeight != 400) parts.Add(((int)style.FontWeight).ToString(CultureInfo.InvariantCulture));
        if (style.FontStretch is not ("" or "normal")) parts.Add(style.FontStretch);
        parts.Add(Px(style.FontSize));
        if (!style.LineHeightIsNormal)
        {
            parts.Add("/");
            parts.Add(style.LineHeightCssText);
        }
        if (!string.IsNullOrWhiteSpace(style.FontFamily))
            // The family list is printed by the one fold the 'font-family' longhand uses, so the
            // shorthand cannot answer '16px Times New Roman' where the longhand answers
            // '16px "Times New Roman"' (measured: a name of several words is quoted).
            parts.Add(Acrux.Core.Css.CssValueText.FoldFamilyNames(style.FontFamily));
        // The size, its slash and the family are printed tight to what they belong to: the
        // reference engine puts one space between the components of the list.
        return string.Join(" ", parts);
    }

    /// <summary>One mask layer list, cycled to the number of mask images (see
    /// Css.MaskKeywordSerializer.LayerList). Shared by all seven geometry longhands so the
    /// image count is derived in exactly one place.</summary>
    private static string MaskLayerList(ComputedStyle style, System.Collections.Generic.IReadOnlyList<string>? layers,
        string? scalar, string initial, System.Func<string, string>? normalize)
    {
        var images = Css.MaskLayerParser.SplitTopLevel(
            string.IsNullOrEmpty(style.MaskImage) ? (style.Mask ?? string.Empty) : style.MaskImage, ',');
        // A mask with no image still has the one layer the shorthand's other parts are written
        // against, so a longer list is truncated to it (measured: 'mask-composite: add, subtract'
        // with no 'mask-image' computes 'add').
        var text = Css.MaskKeywordSerializer.LayerList(layers, scalar,
            Math.Max(1, images.Count), normalize);
        return text.Length > 0 ? text : initial;
    }

    internal static string ColorText(SkiaSharp.SKColor c)
    {
        if (c.Alpha == 255) return $"rgb({c.Red}, {c.Green}, {c.Blue})";
        // A fully transparent color is not spelled 'transparent' on the computed surface: the
        // reference engine prints the rgba() form for it here and everywhere else (measured:
        // 'color: transparent' reads back as 'rgba(0, 0, 0, 0)'), so the keyword never appears.
        // The channels are kept — a transparent red still reads as a transparent red.
        if (c.Alpha == 0) return $"rgba({c.Red}, {c.Green}, {c.Blue}, 0)";
        return $"rgba({c.Red}, {c.Green}, {c.Blue}, {CssValueTokenizer.AlphaText(c.Alpha)})";
    }

    /// <summary>Text form of an optional color. Both the keyword 'currentcolor' and a value the
    /// cascade has not filled in resolve to the element's own text color: the computed value of
    /// a color property never contains the keyword (measured).</summary>
    private static string ResolveColorText(string? value, SkiaSharp.SKColor current)
    {
        if (string.IsNullOrWhiteSpace(value)) return ColorText(current);
        if (string.Equals(value, "currentcolor", StringComparison.OrdinalIgnoreCase)) return ColorText(current);
        return ColorText(ColorParser.Parse(value));
    }

    private static string LengthText(ComputedStyle owner, Length? length, bool cut = false)
    {
        if (length == null) return "auto";
        // A length resolves against the element's own font at computed-value time (CSS Values
        // 3 §7), so 'width: 10em' on a box whose font is 12px reads back as '120px'; a
        // percentage stays a percentage and 'auto' stays a keyword.
        return owner.ComputedLengthCss(length, cut: cut);
    }

    /// <summary>One side of a margin. 'auto' is the keyword CSS 2.1 §10.3.3 lets a page write, but it
    /// is not what the computed surface answers: the free space the side was left to take is nothing
    /// at computed-value time, so the reference engine prints '0px' for it (measured:
    /// 'margin: calc(10px + 2px) auto' computes '12px 0px').</summary>
    private static string MarginText(ComputedStyle owner, Length? length, bool cut = false) =>
        length is AutoLength ? "0px" : LengthText(owner, length, cut);

    /// <summary>A length whose property has no value below zero. The grammar refuses the negative a
    /// page spelled out, but an expression that works out below zero is a declaration the engine
    /// keeps — and what it computes is nothing wide (measured: 'column-width: calc(-1px)',
    /// 'columns: calc(-1px)', 'column-gap: calc(-1px)' and 'row-gap: calc(-1px)' each answer '0px',
    /// while 'outline-offset: calc(-1px)' and 'letter-spacing: calc(-1px)' keep the sign). A value
    /// that still carries a percentage keeps its notation: the engine has not priced it yet, so it
    /// cannot know its sign (measured: 'column-gap: calc(50% - 20px)' reads back as written).</summary>
    private static string ClampedLengthText(ComputedStyle owner, Length? length, bool cut = false)
    {
        var text = LengthText(owner, length, cut);
        return text.StartsWith("-", StringComparison.Ordinal) ? "0px" : text;
    }

    /// <summary>The legacy 'clip' rect with every side priced and none of its words invented: the
    /// four sides come from the same split the grammar answered with, so the value that reaches a
    /// script is the rect the page wrote, in the unit the layout reads.</summary>
    private static string LegacyClipComputedText(ComputedStyle style)
    {
        var sides = CssValueGrammar.LegacyClipSides(style.Clip);
        if (sides == null) return "auto";
        var printed = new List<string>(4);
        foreach (var side in sides)
            printed.Add(side == "auto" ? "auto" : LengthText(style, Length.Parse(side)));
        return "rect(" + string.Join(", ", printed) + ")";
    }

    /// <summary>One side of a scroll inset (CSS Scroll Snap 1 §6.1). The initial value is the
    /// length zero, so an untouched side reads back as '0px' — never as 'auto', which is only
    /// another spelling the page may use for that same zero (measured).</summary>
    /// <summary>The legacy spelling of the line-break slot: the word the page wrote when that word
    /// belongs to the legacy set, and otherwise the modern keyword the slot holds (measured:
    /// 'after-white-space' reads back as itself while 'line-break' beside it answers 'auto').</summary>
    private static string LineBreakText(LineBreakType value) => value.ToString().ToLowerInvariant();

    private static string LegacyLineBreakText(ComputedStyle style) =>
        style.LineBreakAuthored is { } authored
            && authored is "auto" or "loose" or "normal" or "strict" or "after-white-space"
            ? authored : LineBreakText(style.LineBreak);

    private static string ScrollInsetText(ComputedStyle style, Length? length) =>
        length == null ? "0px" : length is AutoLength ? "auto" : LengthText(style, length);

    /// <summary>'scroll-padding' is the inset the other way and starts the other way too: a side
    /// nobody mentioned is 'auto', where 'scroll-margin' answers the initial zero (measured: an
    /// untouched box reads 'auto' from 'scroll-padding' and '0px' from 'scroll-margin').</summary>
    private static string ScrollPaddingText(ComputedStyle style, Length? length) =>
        length == null || length is AutoLength ? "auto" : LengthText(style, length);

    /// <summary>The computed text of <c>text-emphasis-position</c>: the vertical side always, the
    /// horizontal one only when the page put a <c>left</c> there. 'right' is the word the engine
    /// remembers for the pair, and the reference engine never prints it (measured: 'over right' and
    /// 'under right' both compute one word, 'over left' and 'under left' both compute two).</summary>
    private static string EmphasisPositionText(string stored)
    {
        var words = (stored ?? "over").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var kept = new System.Collections.Generic.List<string>(2);
        foreach (var word in words)
        {
            var p = word.ToLowerInvariant();
            if (p is "over" or "under") kept.Add(p);
            else if (p == "left") kept.Add(p);
        }
        return kept.Count == 0 ? "over" : string.Join(" ", kept);
    }

    /// <summary>The computed value of 'font-variant' is the aggregation of every non-initial value
    /// across its longhands — font-variant-caps, -position, -ligatures, -numeric and
    /// -east-asian — in that order, each contributing its own words (measured: setting only
    /// font-variant-ligatures:common-ligatures reads 'font-variant' back as 'common-ligatures',
    /// and font-variant-numeric:lining-nums tabular-nums reads 'lining-nums tabular-nums'). When
    /// every longhand is at its initial the shorthand says 'normal'.</summary>
    private static string FontVariantComputedText(ComputedStyle style)
    {
        var caps = style.FontVariantCaps;
        var position = style.GetEchoed("font-variant-position");
        var ligatures = style.GetEchoed("font-variant-ligatures");
        var numeric = style.GetEchoed("font-variant-numeric");
        var eastAsian = style.GetEchoed("font-variant-east-asian");

        var words = new System.Collections.Generic.List<string>(4);
        if (!string.IsNullOrEmpty(caps) && caps != "normal") words.Add(caps);
        if (!string.IsNullOrEmpty(position) && position != "normal") words.Add(position);
        if (!string.IsNullOrEmpty(ligatures) && ligatures != "normal") words.Add(ligatures);
        if (!string.IsNullOrEmpty(numeric) && numeric != "normal") words.Add(numeric);
        if (!string.IsNullOrEmpty(eastAsian) && eastAsian != "normal") words.Add(eastAsian);

        return words.Count == 0 ? "normal" : string.Join(" ", words);
    }

    /// <summary>The computed value of 'will-change' is the list of identifiers the page named, each
    /// trimmed and joined by a comma with no space (measured: the reference reads
    /// 'will-change: transform,opacity' and 'transform, opacity' back the same way). A custom
    /// property name is left as written — it is an identifier like the rest, and the page's own
    /// spelling of it is preserved; 'auto' and a single keyword pass through unchanged.</summary>
    private static string WillChangeComputedText(string? stored)
    {
        var value = stored?.Trim();
        if (string.IsNullOrEmpty(value) || value == "auto") return "auto";
        if (value.IndexOf(',') < 0) return value;
        var parts = value.Split(',');
        for (int i = 0; i < parts.Length; i++)
            parts[i] = parts[i].Trim();
        return string.Join(",", parts);
    }

    /// <summary>One logical corner's radius, read off the physical corner the box's direction places
    /// it on: 'start-start' is the top-left of a left-to-right box and its top-right in a
    /// right-to-left one (CSS Logical Properties 1 §2). The four cases are the logical corners in
    /// the order start-start, start-end, end-start, end-end.</summary>
    private static string RadiusCorner(ComputedStyle style, int corner)
    {
        bool rtl = IsRtl(style);
        return corner switch
        {
            0 => RadiusText(rtl ? style.BorderTopRightRadius : style.BorderTopLeftRadius,
                             rtl ? style.BorderTopRightRadiusY : style.BorderTopLeftRadiusY),
            1 => RadiusText(rtl ? style.BorderTopLeftRadius : style.BorderTopRightRadius,
                             rtl ? style.BorderTopLeftRadiusY : style.BorderTopRightRadiusY),
            2 => RadiusText(rtl ? style.BorderBottomRightRadius : style.BorderBottomLeftRadius,
                             rtl ? style.BorderBottomRightRadiusY : style.BorderBottomLeftRadiusY),
            _ => RadiusText(rtl ? style.BorderBottomLeftRadius : style.BorderBottomRightRadius,
                             rtl ? style.BorderBottomLeftRadiusY : style.BorderBottomRightRadiusY),
        };
    }

    /// <summary>CSS Overflow 3 §3.3's spelling of the legacy alias keeps its hyphen (measured:
    /// 'word-wrap: break-word' computes 'break-word', where the enum name alone would say
    /// 'breakword').</summary>
    private static string OverflowWrapText(Acrux.Core.Dom.OverflowWrapMode mode) => mode switch
    {
        Acrux.Core.Dom.OverflowWrapMode.BreakWord => "break-word",
        Acrux.Core.Dom.OverflowWrapMode.Anywhere => "anywhere",
        _ => "normal",
    };

    private static string RadiusText(float x, float y)
    {
        var horizontal = RadiusEndpoint(x);
        var vertical = RadiusEndpoint(y);
        if (horizontal == vertical) return horizontal;
        return $"{horizontal} {vertical}";
    }

    /// <summary>One radius endpoint. A percentage is kept as a percentage — that is what the
    /// computed value of 'border-radius' is (CSS Backgrounds 3 §5.3, measured: a 50%/25% corner
    /// reads back as '50% 25%', not as the pixels it will resolve to) — and the engine marks it
    /// by storing the negative of the number, because one float per axis has no room for a
    /// unit.</summary>
    private static string RadiusEndpoint(float radius) =>
        radius < 0 ? $"{CssValueTokenizer.Num(-radius)}%" : Px(radius);

    private static string BackgroundPosText(Length? length, bool cycled = false,
        ComputedStyle? style = null)
    {
        if (length == null) return "0%";
        // PercentLength carries the fraction, so 0.5 is the 50% the platform prints.
        if (length is PercentLength p) return $"{CssValueTokenizer.Num((double)p.Value * 100)}%";
        if (length is PixelLength px) return Px(px.Value);
        // An offset measured from the far edge is reported as the arithmetic it stands for
        // (measured: 'background-position: right 10px bottom 20px' reads back as
        // 'calc(100% - 10px) calc(100% - 20px)') — but only in a layer that was written down:
        // the position shorthand forgets the edge as soon as it repeats its list over the
        // leftover image layers, while the two axis longhands do not (measured: that same
        // position on a two-layer background reads back as 'calc(100% - 10px) calc(100% - 20px),
        // 10px 20px', with 'background-position-x' still saying 'calc(100% - 10px), calc(100% -
        // 10px)'). A quirk of how the reference engine stores the two, not of the grammar.
        if (length is FarEdgeLength far)
            return cycled
                ? BackgroundPosText(far.Offset, style: style)
                : $"calc(100% - {BackgroundPosText(far.Offset, style: style)})";
        // A font-relative or viewport unit has no place left to be relative to once it is computed
        // (CSS Values 3 §7), so it is priced like any other length the computed surface reports
        // (measured: 'background-position-x: 1rem' on a 16px root reads '16px').
        return style != null ? style.ComputedLengthCss(length) : length.ToString();
    }

    /// <summary>The origin as the reference engine prints it: two positional values plus, when it
    /// says something, a depth. The cascade has already filed every keyword on its own axis and
    /// put the lengths in pixels, so all that is left here is the shape of the list — an axis
    /// nobody named keeps the initial '50%' (measured: 'transform-origin: 10px' reads back
    /// '10px 50%'), a lone keyword stands for the axis it names ('bottom' is '50% 100%'), and the
    /// depth is dropped when it is the initial zero (measured: the engine prints two values, never
    /// three, for '50% 50% 0'). Pixels come later, from the host that knows the box.</summary>
    private static string TransformOriginText(string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin)) return "50% 50%";
        var parts = origin.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "50% 50%";
        // 'perspective-origin: right 10px bottom 20px' names an edge and measures from it, which is
        // two offsets the box has to price; the host that knows the box does that (see
        // DocumentHost.TransformOriginUsed), so the four-component spelling is passed along as
        // written rather than folded into a wrong pair of keywords.
        if (parts.Length == 4) return origin.Trim();
        static string Fold(string token) => token.ToLowerInvariant() switch
        {
            "left" => "0%",
            "right" => "100%",
            "top" => "0%",
            "bottom" => "100%",
            "center" => "50%",
            _ => token,
        };
        string x, y;
        if (parts.Length == 1)
        {
            // A single value is a keyword of the vertical axis or a length of the horizontal one
            // (CSS Transforms 1 §3); 'transform-origin: top' is the y axis moving, not the x.
            var only = parts[0].ToLowerInvariant();
            if (only is "top" or "bottom") { x = "50%"; y = Fold(only); }
            else { x = Fold(only); y = "50%"; }
        }
        else
        {
            x = Fold(parts[0]);
            y = Fold(parts[1]);
        }
        if (parts.Length >= 3 && parts[2] != "0" && parts[2] != "0px")
            return $"{x} {y} {parts[2]}";
        return $"{x} {y}";
    }

    private static string BackgroundSizeText(ComputedStyle style)
    {
        // 'cover' and 'contain' are computed values in their own right (CSS Backgrounds 3 §4.8):
        // the reference engine prints the keyword a layer was sized with rather than the box it
        // resolves against, which it does not know at computed-value time.
        if (style.BackgroundSize == BackgroundSizeType.Cover) return "cover";
        if (style.BackgroundSize == BackgroundSizeType.Contain) return "contain";
        var width = SizeEndpointText(style.BackgroundSizeWidth);
        var height = SizeEndpointText(style.BackgroundSizeHeight);
        return SizePairText(width, height);
    }

    /// <summary>One layer of a 'background-size' list, spelled the way the scalar property is.</summary>
    private static string SizeLayerText(BackgroundSizeLayer layer)
    {
        if (layer.Type == BackgroundSizeType.Cover) return "cover";
        if (layer.Type == BackgroundSizeType.Contain) return "contain";
        return SizePairText(SizeEndpointText(layer.Width), SizeEndpointText(layer.Height));
    }

    /// <summary>One layer of a 'background-repeat' list. Two axes that agree are one word, and
    /// the pair that is one axis repeating while the other does not is the 'repeat-x' / 'repeat-y'
    /// the grammar spells with a single word (CSS Backgrounds 3 §4.1.1, measured).</summary>
    private static string RepeatLayerText(BackgroundRepeatPair pair)
    {
        if (pair.X == pair.Y) return RepeatAxisText(pair.X);
        if (pair.X == BackgroundRepeat.Repeat && pair.Y == BackgroundRepeat.NoRepeat) return "repeat-x";
        if (pair.X == BackgroundRepeat.NoRepeat && pair.Y == BackgroundRepeat.Repeat) return "repeat-y";
        return $"{RepeatAxisText(pair.X)} {RepeatAxisText(pair.Y)}";
    }

    private static string RepeatAxisText(BackgroundRepeat axis) =>
        CssEnumFormatter.CssKeywordFromEnum(axis.ToString());

    /// <summary>'background-position' with one entry per image layer: the two axis lists cycle
    /// against each other independently, and a box that has only the position scalars repeats that
    /// one position for every layer (CSS Backgrounds 3 §2, measured against
    /// 'background-image: url(a), url(b); background-position: 10px 20px' reading back twice).</summary>
    private static string BackgroundPositionText(ComputedStyle style)
    {
        var count = BackgroundLayerCount(style);
        var xLayers = style.BackgroundPositionXLayers;
        var yLayers = style.BackgroundPositionYLayers;
        var parts = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            if (i > 0) parts.Append(", ");
            parts.Append(BackgroundPosText(PickAxis(xLayers, style.BackgroundPositionX, i), IsCycledLayer(xLayers, i), style))
                 .Append(' ')
                 .Append(BackgroundPosText(PickAxis(yLayers, style.BackgroundPositionY, i), IsCycledLayer(yLayers, i), style));
        }
        return parts.ToString();
    }

    /// <summary>True for a layer the axis list had to be repeated into rather than one it wrote
    /// down. A list the box never carried is one position, so everything after the first layer
    /// is a repeat of it.</summary>
    private static bool IsCycledLayer(List<Length?>? layers, int index) => index >= (layers?.Count ?? 1);

    private static string BackgroundAxisText(ComputedStyle style, bool horizontal)
    {
        var layers = horizontal ? style.BackgroundPositionXLayers : style.BackgroundPositionYLayers;
        var scalar = horizontal ? style.BackgroundPositionX : style.BackgroundPositionY;
        var count = BackgroundLayerCount(style);
        var parts = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            if (i > 0) parts.Append(", ");
            parts.Append(BackgroundPosText(PickAxis(layers, scalar, i), style: style));
        }
        return parts.ToString();
    }

    private static Length? PickAxis(List<Length?>? layers, Length? scalar, int index) =>
        layers is { Count: > 0 } ? layers[index % layers.Count] : scalar;

    /// <summary>How many layers the background of this box has. An absent or empty image list is
    /// the one layer of 'none' the initial value describes.</summary>
    private static int BackgroundLayerCount(ComputedStyle style) =>
        style.BackgroundImage is { Count: > 0 } images ? images.Count : 1;

    private static string AttachmentText(BackgroundAttachment attachment) => attachment switch
    {
        BackgroundAttachment.Fixed => "fixed",
        BackgroundAttachment.Local => "local",
        _ => "scroll",
    };

    /// <summary>A per-layer background value as the reference engine reports it: exactly one entry
    /// per image layer, the specified list cycled round and its extras truncated (CSS Backgrounds 3
    /// §2, measured: 'background-repeat: repeat, no-repeat' on a one-layer background reads back as
    /// 'repeat', and 'background-origin: border-box, padding-box, content-box' as 'border-box').
    /// With no list at all the scalar the box carries is the entry every layer gets.</summary>
    private static string CycleListText<T>(List<T>? layers, string first, Func<T, string> entry, int count)
    {
        var parts = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            if (i > 0) parts.Append(", ");
            parts.Append(layers is { Count: > 0 } ? entry(layers[i % layers.Count]) : first);
        }
        return parts.ToString();
    }

    /// <summary>The two sides of a layer's size. A pair that ends in 'auto' is printed without
    /// it (measured: 'background-size: 30px auto' reads back as '30px', while 'auto 30px' keeps
    /// both words); a pair that says 'auto' twice is one word (measured: the initial size of a
    /// layer reads back as 'auto', not as 'auto auto').</summary>
    private static string SizePairText(string width, string height)
    {
        if (width == "auto" && height == "auto") return "auto";
        if (height == "auto") return width;
        return $"{width} {height}";
    }

    private static string SizeEndpointText(Length? length)
    {
        if (length == null) return "auto";
        if (length is PercentLength p) return $"{CssValueTokenizer.Num((double)p.Value * 100)}%";
        if (length is PixelLength px) return Px(px.Value);
        return length.ToString();
    }

    /// <summary>One shadow layer, printed the way the platform prints it: the colour first,
    /// then the offsets, and the 'inset' keyword last (CSS Backgrounds 3 §4.3, measured:
    /// 'rgb(9, 8, 7) 1px 2px 3px 4px inset'). The grammar accepts the components in any order,
    /// so the serialisation has to pick one.</summary>
    private static string ShadowText(SkiaSharp.SKColor color, float offsetX, float offsetY,
        float blur, float spread, bool inset, bool withSpread)
    {
        var sb = new StringBuilder();
        sb.Append(ColorText(color)).Append(' ')
          .Append(Px(offsetX)).Append(' ').Append(Px(offsetY)).Append(' ').Append(Px(blur));
        if (withSpread) sb.Append(' ').Append(Px(spread));
        if (inset) sb.Append(" inset");
        return sb.ToString();
    }

    private static string BoxShadowText(ComputedStyle style)
    {
        if (style.BoxShadow == null || style.BoxShadow.Count == 0) return "none";
        var sb = new StringBuilder();
        foreach (var s in style.BoxShadow)
        {
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(ShadowText(s.ColorIsCurrentColor ? style.Color : s.Color, s.OffsetX, s.OffsetY,
                s.BlurRadius, s.Spread, s.Inset, withSpread: true));
        }
        return sb.ToString();
    }

    private static string TextShadowText(ComputedStyle style)
    {
        if (style.TextShadow == null || style.TextShadow.Count == 0) return "none";
        var sb = new StringBuilder();
        foreach (var s in style.TextShadow)
        {
            if (sb.Length > 0) sb.Append(", ");
            // 'text-shadow' has no spread, so its fourth length would be a grammar error; the
            // reference engine still prints the blur and stops (measured: '1px 2px 0px').
            // A shadow with no colour of its own is the text's colour, resolved at computed-value
            // time like the box shadow's is (measured: 'text-shadow: 1px 2px' on a page whose colour
            // is rgb(9,9,9) reads 'rgb(9, 9, 9) 1px 2px 0px').
            sb.Append(ShadowText(s.ColorIsCurrentColor ? style.Color : s.Color,
                s.OffsetX, s.OffsetY, s.BlurRadius, 0, false, withSpread: false));
        }
        return sb.ToString();
    }

    // ============================================================== shorthands
    // A computed style is a snapshot of every property that applies, so a shorthand asked of
    // one answers with the longhands it stands for (CSSOM §6). Two things follow from that and
    // both are measured against the reference engine below: the components come out in the
    // grammar's order, which is not the author's, and a list of four sides collapses to the
    // shortest spelling that says the same thing.

    /// <summary>The computed value of a shorthand, or null when this engine has no model for
    /// the name at all. A shorthand whose parts disagree prints as the empty string, which is
    /// what the platform hands back for e.g. 'border' when the four sides differ.</summary>
    private static string? ShorthandValueOf(ComputedStyle style, string property)
    {
        switch (property)
        {
            // ------------------------------------------------- four-sided lists
            case "margin": return BoxList(style, "margin-top", "margin-right", "margin-bottom", "margin-left");
            case "padding": return BoxList(style, "padding-top", "padding-right", "padding-bottom", "padding-left");
            case "inset": return BoxList(style, "top", "right", "bottom", "left");
            case "border-width": return BoxList(style, "border-top-width", "border-right-width", "border-bottom-width", "border-left-width");
            case "border-style": return BoxList(style, "border-top-style", "border-right-style", "border-bottom-style", "border-left-style");
            case "border-color": return BoxList(style, "border-top-color", "border-right-color", "border-bottom-color", "border-left-color");
            case "scroll-margin":
                return BoxList(style, "scroll-margin-top", "scroll-margin-right",
                    "scroll-margin-bottom", "scroll-margin-left");
            case "scroll-padding":
                return BoxList(style, "scroll-padding-top", "scroll-padding-right",
                    "scroll-padding-bottom", "scroll-padding-left");

            // ------------------------------------------------ logical box pairs
            case "margin-block": return Pair(Longhand(style, "margin-block-start"), Longhand(style, "margin-block-end"));
            case "margin-inline": return Pair(Longhand(style, "margin-inline-start"), Longhand(style, "margin-inline-end"));
            case "padding-block": return Pair(Longhand(style, "padding-block-start"), Longhand(style, "padding-block-end"));
            case "padding-inline": return Pair(Longhand(style, "padding-inline-start"), Longhand(style, "padding-inline-end"));

            // ---------------------------------------------------------- borders
            case "border-top": return BorderSideText(style, "border-top");
            case "border-right": return BorderSideText(style, "border-right");
            case "border-bottom": return BorderSideText(style, "border-bottom");
            case "border-left": return BorderSideText(style, "border-left");
            // The three pair longhands of each logical axis: the two edges' values, printed as the
            // pair the page wrote (measured: 'border-block-color: red blue' computes
            // 'rgb(255, 0, 0) rgb(0, 0, 255)' and 'border-block-style: solid' computes 'solid').
            case "border-block-width":
                return Pair(Longhand(style, "border-block-start-width"),
                            Longhand(style, "border-block-end-width"));
            case "border-block-style":
                return Pair(Longhand(style, "border-block-start-style"),
                            Longhand(style, "border-block-end-style"));
            case "border-block-color":
                return Pair(Longhand(style, "border-block-start-color"),
                            Longhand(style, "border-block-end-color"));
            case "border-inline-width":
                return Pair(Longhand(style, "border-inline-start-width"),
                            Longhand(style, "border-inline-end-width"));
            case "border-inline-style":
                return Pair(Longhand(style, "border-inline-start-style"),
                            Longhand(style, "border-inline-end-style"));
            case "border-inline-color":
                return Pair(Longhand(style, "border-inline-start-color"),
                            Longhand(style, "border-inline-end-color"));
            case "border-block-start": return BorderSideText(style, "border-block-start");
            case "border-block-end": return BorderSideText(style, "border-block-end");
            case "border-inline-start": return BorderSideText(style, "border-inline-start");
            case "border-inline-end": return BorderSideText(style, "border-inline-end");
            case "border": return AllBorders(style);
            case "border-block": return Pair(BorderSideText(style, "border-block-start"),
                                             BorderSideText(style, "border-block-end"));
            case "border-inline": return Pair(BorderSideText(style, "border-inline-start"),
                                              BorderSideText(style, "border-inline-end"));
            case "border-radius": return BorderRadiusText(style);
            case "corner-shape": return CornerShapeText(style);
            case "text-box": return TextBoxText(style);
            case "outline":
                // Measured order: the colour, the style, the width.
                return $"{Longhand(style, "outline-color")} {Longhand(style, "outline-style")} "
                     + $"{Longhand(style, "outline-width")}";

            // ----------------------------------------------------------- boxes
            case "flex":
                return $"{Longhand(style, "flex-grow")} {Longhand(style, "flex-shrink")} "
                     + $"{Longhand(style, "flex-basis")}";
            case "flex-flow":
                return $"{Longhand(style, "flex-direction")} {Longhand(style, "flex-wrap")}";
            case "columns": return ColumnsText(style);
            // Measured: 'column-rule' prints its width, then the style only when it is not the
            // initial 'none', then the colour — so a '3px' rule reads back as '3px rgb(...)'.
            case "column-rule":
            {
                var ruleStyle = Longhand(style, "column-rule-style");
                return ruleStyle == "none"
                    ? $"{Longhand(style, "column-rule-width")} {Longhand(style, "column-rule-color")}"
                    : $"{Longhand(style, "column-rule-width")} {ruleStyle} "
                      + $"{Longhand(style, "column-rule-color")}";
            }
            case "overflow": return Pair(Longhand(style, "overflow-x"), Longhand(style, "overflow-y"));
            case "gap":
            case "grid-gap": return Pair(Longhand(style, "row-gap"), Longhand(style, "column-gap"));
            case "place-content":
                return Pair(Longhand(style, "align-content"), Longhand(style, "justify-content"));
            case "place-items":
                return Pair(Longhand(style, "align-items"), Longhand(style, "justify-items"));
            case "place-self":
                return Pair(Longhand(style, "align-self"), Longhand(style, "justify-self"));

            // ----------------------------------------------------------- text
            case "text-decoration": return TextDecorationText(style);
            case "text-emphasis":
                return $"{TextEmphasisStyleText(style.TextEmphasisStyle)} {ColorText(EmphasisColor(style))}";
            case "list-style":
                // Measured order: position, image, type.
                return $"{Longhand(style, "list-style-position")} {Longhand(style, "list-style-image")} "
                     + $"{Longhand(style, "list-style-type")}";

            // ----------------------------------------------------------- grid
            case "grid-row": return GridLine(Longhand(style, "grid-row-start"), Longhand(style, "grid-row-end"));
            case "grid-column":
                return GridLine(Longhand(style, "grid-column-start"), Longhand(style, "grid-column-end"));
            case "grid-area": return GridAreaText(style);
            case "grid-template": return GridTemplateText(style);
            case "grid": return GridShorthandText(style);

            // -------------------------------------------------------- time lists
            case "animation": return AnimationText(style);
            case "transition": return TransitionText(style);

            // ------------------------------------------------------ backgrounds
            case "background": return BackgroundText(style);
            case "mask": return MaskText(style);

            // ---------------------------------------------------- motion path
            case "offset": return OffsetText(style);
            default: return null;
        }
    }

    /// <summary>The computed value of the <c>offset</c> shorthand (CSS Motion Path 1 §3): the five
    /// longhands in the order the shorthand takes them, with the two the reference engine leaves
    /// out when they say nothing a box on a path does not need — the position when it is
    /// <c>normal</c> and the anchor when it is <c>auto</c>, the latter because the anchor is the
    /// one part the shorthand writes behind a <c>/</c> (all measured: an untouched box reads
    /// <c>none 0px auto 0deg</c>, a box with <c>offset-anchor: right 50%</c> reads
    /// <c>none 0px auto 0deg / 100% 50%</c> and one with <c>offset-position: right 25%</c> reads
    /// <c>100% 25% none 0px auto 0deg</c>).</summary>
    private static string OffsetText(ComputedStyle style)
    {
        var text = EchoedLonghand(style, "offset-path") + " "
                 + EchoedLonghand(style, "offset-distance") + " "
                 + EchoedLonghand(style, "offset-rotate");
        var position = EchoedLonghand(style, "offset-position");
        if (position != "normal") text = position + " " + text;
        var anchor = EchoedLonghand(style, "offset-anchor");
        return anchor == "auto" ? text : text + " / " + anchor;
    }

    /// <summary>An echo-only longhand read through the one table that owns it. A shorthand whose
    /// parts live there cannot use <see cref="Longhand"/>, which asks the typed fields.</summary>
    private static string EchoedLonghand(ComputedStyle style, string name)
        => Get(style, name, includeShorthands: false) ?? "";

    /// <summary>The line list in the engine's own order — the three that draw, then the three that
    /// only say themselves (measured: 'blink underline' computes 'underline blink', and
    /// 'underline overline' keeps that order).</summary>
    private static string TextDecorationLineText(TextDecorationLineType line)
    {
        var parts = new List<string>();
        if (line.HasUnderline()) parts.Add("underline");
        if (line.HasOverline()) parts.Add("overline");
        if (line.HasLineThrough()) parts.Add("line-through");
        if ((line & TextDecorationLineType.Blink) != 0) parts.Add("blink");
        if ((line & TextDecorationLineType.SpellingError) != 0) parts.Add("spelling-error");
        if ((line & TextDecorationLineType.GrammarError) != 0) parts.Add("grammar-error");
        return parts.Count == 0 ? "none" : string.Join(" ", parts);
    }

    /// <summary>One longhand's computed text. An empty fallback rather than null: a shorthand
    /// that is missing a part still has to say something about the parts it has.</summary>
    /// <summary>One axis of 'overflow' as the engine computes it. 'overlay' is accepted and
    /// reported as 'auto', and 'visible' beside an axis that scrolls computes as 'auto' too,
    /// because a box cannot be seen to overflow one edge and clip the other
    /// (CSS Overflow 3 §3.2; measured: 'overflow: visible auto' computes 'auto',
    /// 'overflow: scroll auto' computes 'scroll auto' and 'overflow: overlay' computes 'auto').</summary>
    private static string OverflowAxisText(ComputedStyle style, bool x)
    {
        var mine = x ? style.OverflowX : style.OverflowY;
        var other = x ? style.OverflowY : style.OverflowX;
        string Word(OverflowType value) => value switch
        {
            OverflowType.Hidden => "hidden",
            OverflowType.Scroll => "scroll",
            OverflowType.Auto => "auto",
            OverflowType.Clip => "clip",
            _ => "visible",
        };
        var text = Word(mine);
        if (text != "visible") return text;
        return other is OverflowType.Auto or OverflowType.Scroll ? "auto" : text;
    }

    /// <summary>The eight absolute stretch keywords and the percentage each of them is
    /// (CSS Fonts 4 §6.3, measured at all eight); anything the property already spells as a
    /// percentage says itself, and 'normal' or nothing at all is the 100% the font is drawn at.</summary>
    private static string FontStretchComputed(string? stretch)
    {
        var word = (stretch ?? "").Trim().ToLowerInvariant();
        return word switch
        {
            "" or "normal" => "100%",
            "ultra-condensed" => "50%",
            "extra-condensed" => "62.5%",
            "condensed" => "75%",
            "semi-condensed" => "87.5%",
            "semi-expanded" => "112.5%",
            "expanded" => "125%",
            "extra-expanded" => "150%",
            "ultra-expanded" => "200%",
            _ => word,
        };
    }

    /// <summary>A number the engine prints the way a reference engine does: no trailing zeros, and
    /// a whole weight says itself as an integer ('400', '550', '1.5').</summary>
    private static string TrimmedNumber(double number)
        => number.ToString("0.#################", CultureInfo.InvariantCulture);

    private static string Longhand(ComputedStyle style, string name) => ValueOf(style, name) ?? "";

    /// <summary>The four-value collapse of a box shorthand (CSS 2.1 §5.10.1, measured): a list
    /// that repeats itself once prints as one value, one that mirrors top onto bottom and left
    /// onto right prints as two, and only a list whose left edge differs from its right keeps
    /// all four.</summary>
    private static string BoxList(ComputedStyle style, string top, string right, string bottom,
        string left)
        => BoxListText(Longhand(style, top), Longhand(style, right), Longhand(style, bottom),
            Longhand(style, left));

    private static string BoxListText(string top, string right, string bottom, string left)
    {
        if (left != right) return $"{top} {right} {bottom} {left}";
        if (bottom == top) return top == right ? top : $"{top} {right}";
        return $"{top} {right} {bottom}";
    }

    /// <summary>Two values that a shorthand may say at once. The pair merges into one value when
    /// both halves agree: measured across 'gap', 'overflow', 'margin-block'/'-inline',
    /// 'padding-block'/'-inline', 'border-block'/'-inline' and the 'place-*' properties, every
    /// two-sided shorthand a reference engine prints this way — none keeps the repeat.</summary>
    private static string Pair(string first, string second)
        => first == second ? first : $"{first} {second}";

    private static string BorderSideText(ComputedStyle style, string side)
        => $"{Longhand(style, side + "-width")} {Longhand(style, side + "-style")} "
         + $"{Longhand(style, side + "-color")}";

    /// <summary>The 'border' shorthand: one triple if every side agrees, and nothing at all if
    /// they do not (measured: a box with a dotted left edge and a solid top reads back an empty
    /// 'border', because no single border declaration could have produced the other three).</summary>
    private static string AllBorders(ComputedStyle style)
    {
        var top = BorderSideText(style, "border-top");
        if (top != BorderSideText(style, "border-right")
            || top != BorderSideText(style, "border-bottom")
            || top != BorderSideText(style, "border-left")) return "";
        return top;
    }

    private static string BorderRadiusText(ComputedStyle style)
    {
        var horizontal = BoxListText(
            RadiusEndpoint(style.BorderTopLeftRadius), RadiusEndpoint(style.BorderTopRightRadius),
            RadiusEndpoint(style.BorderBottomRightRadius), RadiusEndpoint(style.BorderBottomLeftRadius));
        var vertical = BoxListText(
            RadiusEndpoint(style.BorderTopLeftRadiusY), RadiusEndpoint(style.BorderTopRightRadiusY),
            RadiusEndpoint(style.BorderBottomRightRadiusY), RadiusEndpoint(style.BorderBottomLeftRadiusY));
        // The two ellipses share one spelling when they are the same shape (CSS Backgrounds 3
        // §5.3, measured: '10px 20% / 30px 5%' and a plain '0px').
        return horizontal == vertical ? horizontal : $"{horizontal} / {vertical}";
    }

    /// <summary>The computed 'corner-shape' synthesised from its four corners: the shape each
    /// physical corner carries, with the exponents that name a known shape said by their own word,
    /// collapsed to the shortest form that still says all four (CSS Rounding 1 §3).</summary>
    /// <summary>The computed 'corner-shape' synthesised from its four longhands, collapsed to the
    /// shortest form that says all four (CSS Rounding 1 §3: TL TR BR BL, eliding a trailing corner
    /// onto the one opposite it — BL from TR, then BR from TL, then TR — exactly as border-radius's
    /// four radii elide). The longhands are echo-only (no <c>ValueOf</c> case), so they are read
    /// through <see cref="ComputedStyle.GetEchoed"/> rather than <see cref="Longhand"/>, which
    /// would return the empty string.</summary>
    private static string CornerShapeText(ComputedStyle style)
    {
        string Corner(string name) => Acrux.Core.Css.Resolver.EchoedProperties.CornerShapeComputedWord(
            style.GetEchoed(name) ?? "round");
        var tl = Corner("corner-top-left-shape");
        var tr = Corner("corner-top-right-shape");
        var br = Corner("corner-bottom-right-shape");
        var bl = Corner("corner-bottom-left-shape");
        if (tl == tr && tr == br && br == bl) return tl;
        if (br == tl && bl == tr) return $"{tl} {tr}";
        if (bl == tr) return $"{tl} {tr} {br}";
        return $"{tl} {tr} {br} {bl}";
    }

    /// <summary>The computed 'text-box' synthesised from its two longhands: the trim, then the edge.
    /// The reference engine elides the default 'trim-both' only when an edge is set beside it
    /// ('trim-both cap text' reads 'cap text') but says a bare 'trim-both' when no edge is
    /// (measured), and the initial reads 'normal'. Both longhands are echo-only, so they are read
    /// through <see cref="ComputedStyle.GetEchoed"/> rather than <see cref="Longhand"/>. The
    /// 'text-box' echo-table entry folds through this too, so a box that named only the longhands
    /// still answers the shorthand (measured: 'text-box-trim: trim-both; text-box-edge: cap
    /// alphabetic' reads 'cap alphabetic', not the initial 'normal').</summary>
    internal static string TextBoxText(ComputedStyle style)
    {
        var trim = style.GetEchoed("text-box-trim") ?? "none";
        var edge = style.GetEchoed("text-box-edge") ?? "auto";
        // A box that named neither axis reads back the property's initial 'normal'.
        if (trim == "none" && edge == "auto") return "normal";
        // 'trim-both' is the default trim, so it is said only when there is no edge beside it.
        if (trim == "trim-both") return edge == "auto" ? "trim-both" : edge;
        return edge == "auto" ? trim : $"{trim} {edge}";
    }

    private static string ColumnsText(ComputedStyle style)
    {
        var width = Longhand(style, "column-width");
        var count = Longhand(style, "column-count");
        if (width == "auto") return count;
        if (count == "auto") return width;
        return $"{width} {count}";
    }

    private static string TextDecorationText(ComputedStyle style)
    {
        // Measured order: line, thickness, style, colour — and a part that is still at its
        // initial is left out, so a plain underline says 'underline' and nothing more. The line's
        // initial is 'none', which is why 'text-decoration: none red' says only the colour, while a
        // value with nothing but initials says 'none' (both measured).
        var parts = new List<string>();
        var line = Longhand(style, "text-decoration-line");
        if (line != "none") parts.Add(line);
        var thickness = Longhand(style, "text-decoration-thickness");
        if (thickness != "auto") parts.Add(thickness);
        var decorationStyle = Longhand(style, "text-decoration-style");
        if (decorationStyle != "solid") parts.Add(decorationStyle);
        if (!style.TextDecorationColorIsAuto) parts.Add(ColorText(style.TextDecorationColor));
        if (parts.Count == 0) parts.Add("none");
        return string.Join(" ", parts);
    }

    /// <summary>The emphasis mark as the computed surface says it: the shape always, and the fill only
    /// when it is not the initial <c>filled</c> — so a page that writes <c>filled</c> reads back the
    /// <c>dot</c> that keyword stands for, <c>open</c> reads <c>open dot</c>, <c>filled circle</c>
    /// reads <c>circle</c> and <c>dot filled</c> reads <c>dot</c> (measured, all four). A string marker
    /// names no shape and takes no fill.</summary>
    private static string TextEmphasisStyleText(string authored)
    {
        var text = (authored ?? "").Trim();
        if (text.Length == 0) return "none";
        if (text[0] is '"' or '\'') return text;
        string fill = null, shape = null;
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var lower = word.ToLowerInvariant();
            if (lower is "filled" or "open") fill = lower;
            else if (lower == "none") return "none";
            else shape = lower;
        }
        // A fill with no shape beside it still asks for the default shape, and the default shape with
        // the default fill is one word (measured: 'filled' computes 'dot').
        if (shape == null) return fill == "open" ? "open dot" : "dot";
        return fill == "open" ? "open " + shape : shape;
    }

    private static SkiaSharp.SKColor EmphasisColor(ComputedStyle style) =>
        string.IsNullOrWhiteSpace(style.TextEmphasisColor)
        || style.TextEmphasisColor.Equals("currentcolor", StringComparison.OrdinalIgnoreCase)
            ? style.Color
            : ColorParser.Parse(style.TextEmphasisColor);

    /// <summary>A grid line pair as the engine prints it: the trailing <c>auto</c> is what an
    /// omitted end line means, so 'grid-column: span 2' reads 'span 2' and only a second line that
    /// says something of its own is printed (measured; '1 / 3' keeps both).</summary>
    /// <summary>True when the element's writing mode runs its inline axis vertically, which swaps
    /// the inline and block axes relative to the horizontal modes this engine lays out (CSS Writing
    /// Modes 4 §2: 'vertical-rl', 'vertical-lr', 'sideways-lr' and 'sideways-rl' all do).</summary>
    private static bool VerticalWriting(ComputedStyle style)
        => style.WritingMode is WritingModeType.VerticalRl or WritingModeType.VerticalLr
            or WritingModeType.SidewaysLr or WritingModeType.SidewaysRl;

    /// <summary>A minimum size: the initial is the 'auto' the page may write, and the reference
    /// engine computes that spelling to the zero it stands for (measured: 'min-width: auto' reads
    /// 'auto' in the specified value and '0px' in the computed one).</summary>
    private static string MinLengthText(ComputedStyle style, Length? length, bool cut = false)
    {
        // A minimum with nothing written at it is the number zero, not the keyword 'auto': the
        // reference engine answers '0px' (measured, and the same answer a dropped
        // 'min-width: none' falls back to). 'auto' written on purpose means the same zero.
        if (length == null) return "0px";
        var text = LengthText(style, length, cut);
        return text.Equals("auto", StringComparison.OrdinalIgnoreCase) ? "0px" : text;
    }

    /// <summary>A maximum whose length priced to nothing worth naming: the property's own initial
    /// 'none' is the answer, never the keyword 'auto' (measured: 'max-height: calc-size(auto,
    /// size + 1em)' computes 'none', where an unpriced calc-size() fell back to an auto length).</summary>
    private static string AutoTextAsNone(string text) =>
        text.Equals("auto", StringComparison.OrdinalIgnoreCase) ? "none" : text;

    private static string GridLine(string start, string end) =>
        end == "auto" ? start : (start == "auto" && end == "auto" ? "auto" : $"{start} / {end}");

    private static string GridAreaText(ComputedStyle style)
    {
        // row-start / column-start / row-end / column-end, with the trailing 'auto's dropped
        // (measured: 'grid-area: 1 / 2 / span 2 / auto' reads back as '1 / 2 / span 2').
        var lines = new[]
        {
            Longhand(style, "grid-row-start"), Longhand(style, "grid-column-start"),
            Longhand(style, "grid-row-end"), Longhand(style, "grid-column-end"),
        };
        int last = lines.Length - 1;
        while (last > 0 && lines[last] == "auto") last--;
        if (last == 0 && lines[0] == "auto") return "auto";
        // A named area is ONE word, not four: 'grid-area: main' puts the name on all four lines and
        // reads back 'main', while four equal NUMBERS keep the list ('1 / 1 / 1 / 1' — both measured).
        if (lines[0] == lines[1] && lines[1] == lines[2] && lines[2] == lines[3]
            && Acrux.Core.Css.ShorthandExpander.NamesAnArea(lines[0])) return lines[0];
        return string.Join(" / ", lines, 0, last + 1);
    }

    private static string GridTemplateText(ComputedStyle style)
    {
        var rows = GridTemplateRowsText(style);
        var columns = GridTemplateColumnsText(style);
        if (rows == "none" && columns == "none") return "none";
        // The column list is said only when there is one: a template that names its rows and stays
        // silent about the columns says just the rows (measured: 'grid-template: "a" 1px' computes
        // '"a" 1px' and 'grid-template: 1px / 2px' computes both sides of the slash).
        if (columns == "none") return rows;
        return $"{rows} / {columns}";
    }

    /// <summary>CSS Grid 1 §7.2.1: the <c>grid</c> shorthand's computed value is the six parts the
    /// shorthand owns, said in its own order and separated by slashes — the two axes, the areas,
    /// the flow, and the two implicit lists. Every one of them is said even when it is the initial,
    /// because the line has to read back as a template (measured: an untouched box computes
    /// 'none / none / none / row / auto / auto' and 'grid: 1px / 2px' computes
    /// '1px / 2px / none / row / auto / auto'). A row list the areas alone define is said as one
    /// 'auto' per row, which is the track each of those rows takes.</summary>
    private static string GridShorthandText(ComputedStyle style)
    {
        var areas = AreaRowStrings(style.GridTemplateAreas);
        // The axes are read through their own longhands, and an axis the named areas alone define is
        // said as one 'auto' per row (measured: 'grid: "a" / 1px' computes 'auto / 1px / "a" / row
        // / auto / auto' — the areas in their own slot, the tracks they stand for in the axis).
        var rows = Longhand(style, "grid-template-rows");
        if (rows == "none" && areas.Count > 0)
            rows = string.Join(" ", areas.Select(_ => "auto"));
        var columns = Longhand(style, "grid-template-columns");
        return string.Join(" / ", rows, columns,
            areas.Count > 0 ? string.Join(" ", areas) : "none",
            Longhand(style, "grid-auto-flow"),
            Longhand(style, "grid-auto-rows"),
            Longhand(style, "grid-auto-columns"));
    }

    /// <summary>The column side of 'grid-template': the list as authored (measured keeps the
    /// '1fr' and the 'repeat()', where the longhand has already been replaced by the used
    /// sizes), or the used sizes when nothing was authored — that is the one case the shorthand
    /// reports a layout result.</summary>
    private static string GridTemplateColumnsText(ComputedStyle style)
    {
        var authored = string.IsNullOrWhiteSpace(style.GridTemplateColumns)
            ? null : style.GridTemplateColumns!.Trim();
        if (authored != null && authored != "none") return authored;
        return style.GridUsedColumnSizes is { Length: > 0 } used
            ? string.Join(" ", used.Select(v => Px(v))) : "none";
    }

    /// <summary>The row side of 'grid-template', with the named areas written in front of the
    /// tracks they occupy (measured: 'grid-template-areas: "a" "b"' over two rows reads back
    /// '"a" 10px "b" 20px'). An engine that has not been asked to lay the grid out reports the
    /// list without them.</summary>
    private static string GridTemplateRowsText(ComputedStyle style)
    {
        var authored = string.IsNullOrWhiteSpace(style.GridTemplateRows)
            ? null : style.GridTemplateRows!.Trim();
        // 'subgrid' is not supported: the reference engine drops it to the initial 'none'
        // (measured: 'grid-template-rows: subgrid' reads 'none').
        if (string.Equals(authored, "subgrid", StringComparison.OrdinalIgnoreCase))
            return "none";
        var list = authored != null && authored != "none"
            ? authored
            : style.GridUsedRowSizes is { Length: > 0 } used
                ? string.Join(" ", used.Select(v => Px(v))) : "none";
        if (list == "none") return list;
        var areas = AreaRowStrings(style.GridTemplateAreas);
        return areas.Count > 0 ? InterleaveAreas(areas, list) : list;
    }

    /// <summary>One quoted string per row of 'grid-template-areas', in the author's own
    /// spelling of the names.</summary>
    private static List<string> AreaRowStrings(string? areas)
    {
        var rows = new List<string>();
        if (string.IsNullOrWhiteSpace(areas)) return rows;
        int pos = 0;
        while (pos < areas.Length)
        {
            int open = areas.IndexOf('"', pos);
            if (open < 0) break;
            int close = areas.IndexOf('"', open + 1);
            if (close < 0) break;
            rows.Add($"\"{areas.Substring(open + 1, close - open - 1)}\"");
            pos = close + 1;
        }
        return rows;
    }

    /// <summary>Put each area string in front of the track of the same index; tracks beyond the
    /// last area keep their own size and the extra area strings are dropped.</summary>
    private static string InterleaveAreas(List<string> areas, string list)
    {
        var tracks = SplitTrackTokens(list);
        if (tracks.Count == 0) return string.Join(" ", areas);
        // A row the areas alone define has an 'auto' track nobody wrote, and the template says the
        // area and not the track it stands for (measured: 'grid-template: "a"' computes '"a"',
        // while '"a" 1px' keeps the track beside its name).
        tracks = tracks.Where(t => !t.Equals("auto", StringComparison.OrdinalIgnoreCase)).ToList();
        if (tracks.Count == 0) return string.Join(" ", areas);
        var parts = new List<string>(tracks.Count);
        for (int i = 0; i < tracks.Count; i++)
            parts.Add(i < areas.Count ? $"{areas[i]} {tracks[i]}" : tracks[i]);
        return string.Join(" ", parts);
    }

    /// <summary>The track list as the CSSOM reports it: the used sizes, with the author's line
    /// names kept between them while they still fit (measured: '[a] 1fr [b] 1fr [c]' in a 100px
    /// grid reads back '[a] 50px [b] 50px [c]'). A list that does not divide into as many
    /// tracks as the layout resolved — a 'repeat()' is the usual case — keeps only the sizes.</summary>
    private static string GridTrackListText(string? specified, float[]? used)
    {
        var authored = string.IsNullOrWhiteSpace(specified) ? null : specified!.Trim();
        // 'subgrid' is not supported: the reference engine drops it to the initial 'none'
        // (measured: 'grid-template-rows: subgrid' reads 'none').
        if (string.Equals(authored, "subgrid", StringComparison.OrdinalIgnoreCase))
            return "none";
        if (used == null || used.Length == 0) return authored == null ? "none" : TrackListText(authored);
        var sizes = used.Select(v => Px(v)).ToList();
        if (authored == null || authored == "none") return string.Join(" ", sizes);
        return InterleaveLineNames(authored, sizes) ?? string.Join(" ", sizes);
    }

    /// <summary>Rebuild a track list from the author's line-name groups and a new size per
    /// track, or null when the authored text does not describe that many tracks.</summary>
    private static string? InterleaveLineNames(string authored, IReadOnlyList<string> sizes)
    {
        var groups = new List<List<string>>();     // names before each track, plus a trailing group
        var tracks = new List<string>();
        var pending = new List<string>();
        foreach (var token in SplitTrackTokensWithNames(authored))
        {
            if (token.StartsWith("[")) pending.Add(token);
            else { groups.Add(pending); pending = new List<string>(); tracks.Add(token); }
        }
        groups.Add(pending);
        if (tracks.Count != sizes.Count) return null;
        var parts = new List<string>(sizes.Count * 2);
        for (int i = 0; i < sizes.Count; i++)
        {
            if (groups[i].Count > 0) parts.Add(string.Join(" ", groups[i]));
            parts.Add(sizes[i]);
        }
        if (groups.Count > sizes.Count && groups[^1].Count > 0) parts.Add(string.Join(" ", groups[^1]));
        return string.Join(" ", parts);
    }

    /// <summary>Split a track list into its top-level tokens, keeping '[…]' groups, quoted
    /// strings and functions in one piece.</summary>
    private static List<string> SplitTrackTokens(string list)
        => SplitTrackTokensWithNames(list).Where(t => !t.StartsWith("[")).ToList();

    private static List<string> SplitTrackTokensWithNames(string list)
    {
        var tokens = new List<string>();
        int i = 0;
        while (i < list.Length)
        {
            while (i < list.Length && (char.IsWhiteSpace(list[i]) || list[i] == ',')) i++;
            if (i >= list.Length) break;
            int start = i;
            int depth = 0;
            bool quoted = false;
            while (i < list.Length)
            {
                char c = list[i];
                if (quoted) { if (c == '"') quoted = false; }
                else if (c == '"') quoted = true;
                else if (c == '[' || c == '(') depth++;
                else if (c == ']' || c == ')') depth--;
                else if (depth == 0 && (char.IsWhiteSpace(c) || c == ',')) break;
                i++;
            }
            tokens.Add(list.Substring(start, i - start));
        }
        return tokens;
    }

    private static string AnimationText(ComputedStyle style)
    {
        // One item per layer, in the grammar's order, and a part still at its initial is left
        // out (measured: '1s a, 2s linear b' for two animations whose other parts are default).
        var names = List(Longhand(style, "animation-name"));
        // The duration is read from the field and not from the longhand's computed text, because
        // the two say different things: 'animation-duration' resolves its 'auto' to the '0s' a box
        // without a timeline runs for (measured), while the shorthand has to know that the page
        // never said a duration at all in order to leave it out.
        var durations = List(string.IsNullOrWhiteSpace(style.AnimationDuration)
            ? "auto" : style.AnimationDuration!.Trim());
        var timings = List(Longhand(style, "animation-timing-function"));
        var delays = List(Longhand(style, "animation-delay"));
        var counts = List(Longhand(style, "animation-iteration-count"));
        var directions = List(Longhand(style, "animation-direction"));
        var fills = List(Longhand(style, "animation-fill-mode"));
        var states = List(Longhand(style, "animation-play-state"));
        int layers = System.Math.Max(names.Count, durations.Count);
        var items = new List<string>(System.Math.Max(1, layers));
        for (int i = 0; i < System.Math.Max(1, layers); i++)
        {
            var parts = new List<string>(8);
            var duration = At(durations, i);
            var delay = At(delays, i);
            // 'auto' is the duration a layer has when nothing said how long it runs, and it is the
            // value the computed shorthand leaves out — while a '0s' the page wrote is a duration the
            // engine was told to use and says itself (measured: 'animation: auto' computes 'none'
            // and 'animation: 0s' computes '0s'). The two times are one pair besides: a delay only
            // reads as a delay with the duration in front of it, so an unsaid duration is written
            // out as the '0s' it resolves to ('animation: -1s' computes '0s -1s', both measured).
            var unsaid = duration.Equals("auto", StringComparison.OrdinalIgnoreCase);
            var saysDuration = !unsaid || (delay != "0s" && delay.Length > 0);
            if (saysDuration && duration.Length > 0) parts.Add(unsaid ? "0s" : duration);
            AddUnlessAt(parts, At(timings, i), "ease");
            if (delay != "0s" && delay.Length > 0) parts.Add(delay);
            AddUnlessAt(parts, At(counts, i), "1");
            AddUnlessAt(parts, At(directions, i), "normal");
            AddUnlessAt(parts, At(fills, i), "none");
            AddUnlessAt(parts, At(states, i), "running");
            var name = At(names, i);
            if (parts.Count == 0) items.Add(name.Length == 0 ? "none" : name);
            else if (name.Length > 0 && name != "none") { parts.Add(name); items.Add(string.Join(" ", parts)); }
            else items.Add(string.Join(" ", parts));
        }
        return items.Count == 1 && items[0] == "none" ? "none" : string.Join(", ", items);
    }

    private static string TransitionText(ComputedStyle style)
    {
        var properties = List(Longhand(style, "transition-property"));
        var durations = List(Longhand(style, "transition-duration"));
        var timings = List(Longhand(style, "transition-timing-function"));
        var delays = List(Longhand(style, "transition-delay"));
        // The number of transitions is the number of properties named (CSS Transitions 1 §2): the
        // duration/timing/delay lists cycle against it, and a longer one is truncated rather than
        // growing the count (measured: 'transition-duration:1s,2s' with 'transition-property' at
        // its initial 'all' is one transition, so the shorthand reads '1s' and not '1s, 2s').
        int layers = properties.Count;
        var items = new List<string>(System.Math.Max(1, layers));
        for (int i = 0; i < System.Math.Max(1, layers); i++)
        {
            var parts = new List<string>(4);
            AddUnlessAt(parts, At(properties, i), "all");
            AddUnlessAt(parts, At(durations, i), "0s");
            AddUnlessAt(parts, At(timings, i), "ease");
            AddUnlessAt(parts, At(delays, i), "0s");
            items.Add(parts.Count == 0 ? "all" : string.Join(" ", parts));
        }
        return string.Join(", ", items);
    }

    private static List<string> List(string text)
    {
        var items = Css.MaskLayerParser.SplitTopLevel(text ?? "", ',');
        var kept = new List<string>(items.Count);
        foreach (var item in items)
        {
            var trimmed = item.Trim();
            if (trimmed.Length > 0) kept.Add(trimmed);
        }
        return kept;
    }

    private static string At(List<string> list, int index) =>
        list.Count == 0 ? "" : list[index % list.Count];

    private static void AddUnlessAt(List<string> into, string value, string initial)
    {
        if (value.Length == 0 || value == initial) return;
        into.Add(value);
    }

    private static string BackgroundText(ComputedStyle style)
    {
        var images = style.BackgroundImage is { Count: > 0 }
            ? new List<string>(style.BackgroundImage)
            : new List<string> { "none" };
        var color = Longhand(style, "background-color");
        // Each layer may carry its own repeat/position/size/attachment/boxes, so every field is
        // read per layer (measured: 'url(a.png), url(b.png)' repeats each layer once, it does not
        // print 'repeat, repeat' inside one layer).
        var repeatL = List(Longhand(style, "background-repeat"));
        var attachmentL = List(Longhand(style, "background-attachment"));
        var positionL = List(Longhand(style, "background-position"));
        var sizeL = List(Longhand(style, "background-size"));
        var originL = List(Longhand(style, "background-origin"));
        var clipL = List(Longhand(style, "background-clip"));
        var items = new List<string>(images.Count);
        for (int i = 0; i < images.Count; i++)
        {
            var repeat = At(repeatL, i);
            var attachment = At(attachmentL, i);
            var position = At(positionL, i);
            var size = At(sizeL, i);
            var origin = At(originL, i);
            var clip = At(clipL, i);
            var parts = new List<string>(8)
            {
                // The colour belongs to the last layer only (CSS Backgrounds 3 §4.3), and the
                // layers before it say the initial colour — in its rgba() spelling, because a
                // computed color is never the keyword 'transparent' (measured).
                i == images.Count - 1 ? color : ColorText(new SkiaSharp.SKColor(0, 0, 0, 0)),
                // The image is read back the way the 'background-image' longhand prints it: an
                // absolute url in quotes, not the relative token the page wrote.
                Css.ImageValueCanonicalizer.Canonicalize(images[i]), repeat, attachment,
                // The size is part of the position slot even when it is the initial 'auto'
                // (measured: '0% 0% / auto' is what a plain layer reads back as).
                $"{position} / {size}",
                origin, clip,
            };
            items.Add(string.Join(" ", parts));
        }
        return string.Join(", ", items);
    }

    private static string MaskText(ComputedStyle style)
    {
        var images = List(string.IsNullOrEmpty(style.MaskImage) ? (style.Mask ?? "none") : style.MaskImage!);
        if (images.Count == 0) images.Add("none");
        var position = MaskLayerList(style, style.MaskPositionLayers, style.MaskPosition, "0% 0%",
            Css.MaskKeywordSerializer.Position);
        var size = MaskLayerList(style, style.MaskSizeLayers, style.MaskSize, "auto", null);
        var repeat = MaskLayerList(style, style.MaskRepeatLayers, style.MaskRepeat, "repeat",
            Css.MaskKeywordSerializer.Repeat);
        var origin = MaskLayerList(style, style.MaskOriginLayers, style.MaskOrigin, "border-box", null);
        var clip = MaskLayerList(style, style.MaskClipLayers, style.MaskClip, "border-box", null);
        var composite = MaskLayerList(style, style.MaskCompositeLayers, style.MaskComposite, "add", null);
        var mode = MaskLayerList(style, style.MaskModeLayers, style.MaskMode, "match-source", null);
        var items = new List<string>(images.Count);
        for (int i = 0; i < images.Count; i++)
        {
            // The image is said only when there is an image: 'none' is what a mask layer means with
            // nothing written on it, so 'mask: 1px' computes the position alone
            // (measured), and a layer whose every part is initial computes 'none'.
            var image = At(images, i);
            var parts = new List<string>(7);
            // The image prints the way the 'mask-image' longhand prints one, colours and all
            // (measured: 'mask: linear-gradient(red, blue)' computes the gradient with rgb()s).
            if (image.Length > 0 && image != "none")
                parts.Add(Css.ImageValueCanonicalizer.Canonicalize(image));
            var p = At(List(position), i);
            var s = At(List(size), i);
            // A size needs the position it belongs to: '0% 0% / 50% 50%' reads the position even at
            // its initial once a size is present, because '/ size' cannot stand alone (measured:
            // 'mask-size: 50% 50%' alone computes '0% 0% / 50% 50%').
            if (p.Length > 0 && (p != "0% 0%" || (s.Length > 0 && s != "auto"))) parts.Add(p);
            if (s.Length > 0 && s != "auto") { parts.Add("/"); parts.Add(s); }
            var r = At(List(repeat), i);
            // A mask layer that only repeats says nothing: the initial is 'repeat' for one axis and
            // 'repeat repeat' for two (measured, both).
            if (!Acrux.Core.Css.MaskLayerParser.RepeatIsInitial(r)) parts.Add(r);
            // The two boxes are one pair, and the pair has four shapes (all measured): a pair at
            // its initial says nothing at all, a single box is ONE word, unequal boxes are both said
            // in origin-then-clip order even when the origin is the initial one, and 'no-clip'
            // replaces the clip half so a border-box origin beside it is silence.
            var o = At(List(origin), i);
            var c = At(List(clip), i);
            if (o.Length == 0) o = "border-box";
            if (c.Length == 0) c = "border-box";
            if (c == "no-clip")
            {
                if (o != "border-box") parts.Add(o);
                parts.Add("no-clip");
            }
            else if (o == c)
            {
                if (o != "border-box") parts.Add(o);
            }
            else if (o != "border-box" || c != "border-box")
            {
                parts.Add(o);
                parts.Add(c);
            }
            // Then the composite and the mode, each left out while it sits at its initial
            // (measured order: '... no-repeat content-box exclude luminance').
            var k = At(List(composite), i);
            if (k.Length > 0 && k != "add") parts.Add(k);
            var m = At(List(mode), i);
            if (m.Length > 0 && m != "match-source") parts.Add(m);
            items.Add(parts.Count > 0 ? string.Join(" ", parts) : "none");
        }
        return string.Join(", ", items);
    }
}
