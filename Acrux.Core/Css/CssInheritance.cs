using Acrux.Core.Dom;

namespace Acrux.Core.Css;

/// <summary>
/// The single definition of which computed properties inherit.
///
/// There used to be two hand-maintained copies of this list — CascadeResolver.InheritProperties
/// and StyleResolver.InheritProperties — and the copy that actually ran had drifted behind by
/// twenty-four inherited properties, so declaring <c>caret-color</c>, <c>text-emphasis</c>,
/// <c>pointer-events</c>, <c>hyphens</c>, <c>orphans</c> and friends on an ancestor was silently
/// ignored by every descendant. Both call sites now delegate here; add a property once.
///
/// Everything not listed keeps its initial value on a child, which is correct for the
/// non-inherited majority (CSS 2.1 §6.1.2 plus each module's own 'Inherited:' line).
/// </summary>
public static class CssInheritance
{
    public static void Apply(ComputedStyle child, ComputedStyle parent)
    {
        // Color and the font chain (CSS Color 3 §2; CSS Fonts 4 §2–§7).
        child.Color = parent.Color;
        child.FontFamily = parent.FontFamily;
        child.FontSize = parent.FontSize;
        // The 'is this still the default size?' state travels with the inherited value: a
        // descendant of an element that authored a size must not substitute the monospace
        // generic's default (see ComputedStyle.FontSizeIsDefault).
        child.FontSizeIsDefault = parent.FontSizeIsDefault;
        child.FontWeight = parent.FontWeight;
        // The number is what 'bolder'/'lighter' are read against (CSS Fonts 4 §4.2), so it has to
        // travel with the enum the face selection uses — a child of 'font-weight: 300' is bolder
        // *than 300*, and the reference engine answers 400 for it (measured at parents 100 to 900).
        child.FontWeightNumber = parent.FontWeightNumber;
        child.InheritedFontWeightNumber = parent.FontWeightNumber;
        child.FontStyle = parent.FontStyle;
        // The authored angle is part of the inherited 'font-style' value: an element that
        // inherits 'oblique 20deg' must keep the 20deg, or it degrades into a request for the
        // family's own slanted face and paints a different slant than its parent's.
        child.FontStyleObliqueDegrees = parent.FontStyleObliqueDegrees;
        child.FontVariant = parent.FontVariant;
        child.FontVariantCaps = parent.FontVariantCaps;
        child.FontStretch = parent.FontStretch;
        child.FontKerning = parent.FontKerning;
        child.FontSynthesis = parent.FontSynthesis;
        child.FontOpticalSizing = parent.FontOpticalSizing;
        child.FontVariationSettings = parent.FontVariationSettings;
        child.FontFeatureSettings = parent.FontFeatureSettings;
        child.FontSizeAdjust = parent.FontSizeAdjust;
        child.FontSizeAdjustTag = parent.FontSizeAdjustTag;
        // 'line-height' inherits its computed value, so the 'normal' flag and any absolute
        // length must travel with the multiplier.
        child.LineHeight = parent.LineHeight;
        child.LineHeightIsNormal = parent.LineHeightIsNormal;
        child.LineHeightPx = parent.LineHeightPx;

        // Text (CSS Text 3/4; the modular white-space longhands inherit exactly like the
        // shorthand they feed).
        child.TextAlign = parent.TextAlign;
        // The legacy '-webkit-' spelling is part of the inherited computed value, not a decoration
        // on the element that wrote it (measured: a child of 'text-align: -webkit-center' computes
        // '-webkit-center'), and 'match-parent' resolves against the parent's direction.
        child.TextAlignLegacyKeyword = parent.TextAlignLegacyKeyword;
        child.ParentDirection = parent.Direction;
        child.TextAlignLast = parent.TextAlignLast;
        child.WhiteSpace = parent.WhiteSpace;
        child.WhiteSpaceCollapse = parent.WhiteSpaceCollapse;
        child.TextWrapMode = parent.TextWrapMode;
        child.TextWrapStyle = parent.TextWrapStyle;
        child.TextWrap = parent.TextWrap;
        child.WordBreak = parent.WordBreak;
        child.OverflowWrap = parent.OverflowWrap;
        child.LineBreak = parent.LineBreak;
        child.Hyphens = parent.Hyphens;
        child.HyphenateCharacter = parent.HyphenateCharacter;
        child.TextJustify = parent.TextJustify;
        child.TextRendering = parent.TextRendering;
        child.TextTransform = parent.TextTransform;
        child.LetterSpacing = parent.LetterSpacing;
        child.WordSpacing = parent.WordSpacing;
        child.LetterSpacingIsNormal = parent.LetterSpacingIsNormal;
        child.WordSpacingIsNormal = parent.WordSpacingIsNormal;
        // An authored percentage is inherited with the property, and stays a percentage on the
        // computed surface of the child too (measured: a child of 'letter-spacing: 50%' reads '50%').
        child.LetterSpacingPercent = parent.LetterSpacingPercent;
        child.WordSpacingPercent = parent.WordSpacingPercent;
        // Both adjust the way text is laid out on the way down, and the reference engine carries them
        // to a child that wrote nothing of its own (measured: a child of 'text-size-adjust: 50%'
        // reads '50%' and one of '-webkit-line-break: after-white-space' reads the same word, while
        // 'initial-letter' does not inherit at all).
        child.TextSizeAdjust = parent.TextSizeAdjust;
        child.LineBreakAuthored = parent.LineBreakAuthored;
        child.TextIndent = parent.TextIndent;
        child.TextIndentPercent = parent.TextIndentPercent;
        child.TextIndentHanging = parent.TextIndentHanging;
        child.TextIndentEachLine = parent.TextIndentEachLine;
        child.TabSize = parent.TabSize;
        child.TabSizePx = parent.TabSizePx;
        child.Quotes = parent.Quotes;
        child.TextShadow = new System.Collections.Generic.List<TextShadowValue>(parent.TextShadow);
        child.TextEmphasis = parent.TextEmphasis;
        child.TextEmphasisColor = parent.TextEmphasisColor;
        child.TextEmphasisStyle = parent.TextEmphasisStyle;
        child.TextEmphasisPosition = parent.TextEmphasisPosition;
        child.RubyPosition = parent.RubyPosition;

        // Lists (CSS Lists 3 §3).
        child.ListStyleType = parent.ListStyleType;
        child.ListStyleTypeName = parent.ListStyleTypeName;
        child.ListStyleTypeString = parent.ListStyleTypeString;
        child.ListStylePosition = parent.ListStylePosition;

        // CSS Text Security: the mask is a property of the text, and the text of a descendant is
        // its parent's text (measured: a span inside a masked element reads 'disc' and draws
        // bullets).
        child.TextSecurity = parent.TextSecurity;

        // The legacy properties that inherit and that no layout step reads — the text paint pair,
        // the font smoothing, the tap highlight and the edit mode (measured per name).
        foreach (var legacyName in Css.Resolver.CssPropertyTraits.InheritedLegacyNames)
        {
            var inherited = parent.GetDeclaredOnlyValue(legacyName);
            if (inherited != null && child.GetDeclaredOnlyValue(legacyName) == null)
                child.SetDeclaredOnlyValue(legacyName, inherited);
        }

        // The echo-only properties that inherit (CSS 2 §11.1 paint, Fonts 4 §9 variants, the SVG
        // keyword family, Color Adjust 1): the same table that gives them their grammar and their
        // computed text says whether they run down the tree, so one loop covers all of them and a
        // new entry cannot be given an 'Inherited' flag that nothing reads.
        foreach (var echo in Acrux.Core.Css.Resolver.EchoedProperties.InheritedEntries)
        {
            var value = parent.GetEchoed(echo.Name);
            if (value != null) child.SetEchoed(echo.Name, value);
        }

        // Custom properties inherit by default (CSS Variables 1 §3.1): a child that wrote none of
        // its own keeps the parent's (measured: a child of '--x: 10px' answers '10px'). One the
        // child DID write stays as written — copying only the missing ones below.
        foreach (var kv in parent.GetAllCustomProperties())
            if (child.GetCustomProperty(kv.Key) == null)
                child.SetCustomProperty(kv.Key, kv.Value);

        // Box, direction and interaction.
        child.Visibility = parent.Visibility;
        // SVG 2 §11: 'paint-order' is a property of the element's painting and runs down the tree
        // like the rest of the SVG family (measured: a child of 'paint-order: stroke' reads
        // 'stroke', where 'grid-auto-flow' beside it stays at its initial 'row').
        child.PaintOrder = parent.PaintOrder;
        // SVG 2 §13: the three rendering hints ask how the subtree is to be drawn, so each runs
        // down the tree with 'paint-order' (measured: a child of 'crispEdges' reads 'crispEdges',
        // where a box that wrote nothing beside it keeps the 'auto' it started with).
        child.ShapeRendering = parent.ShapeRendering;
        child.ColorRendering = parent.ColorRendering;
        child.ColorInterpolation = parent.ColorInterpolation;
        child.Cursor = parent.Cursor;
        child.Direction = parent.Direction;
        child.WritingMode = parent.WritingMode;
        child.CaptionSide = parent.CaptionSide;
        child.EmptyCells = parent.EmptyCells;
        child.BorderCollapse = parent.BorderCollapse;
        child.BorderSpacing = parent.BorderSpacing;
        child.BorderRowSpacing = parent.BorderRowSpacing;
        child.Orphans = parent.Orphans;
        child.Widows = parent.Widows;
        child.ImageRendering = parent.ImageRendering;
        // 'math-style' is a property of the formula's text, so it runs down the tree with the rest
        // of the font chain (measured: a child of 'math-style: compact' reads 'compact').
        child.MathStyle = parent.MathStyle;
        // CSS Color Adjust 1 §9: the scheme an element asks for is inherited, and a descendant that
        // writes nothing keeps its parent's (measured: a child of 'color-scheme: dark' reads 'dark').
        child.ColorScheme = parent.ColorScheme;
        child.AccentColor = parent.AccentColor;
        child.CaretColor = parent.CaretColor;
        child.EffectiveColorScheme = parent.EffectiveColorScheme;
        child.ForcedColorAdjust = parent.ForcedColorAdjust;
        child.PointerEvents = parent.PointerEvents;
        child.UserSelect = parent.UserSelect;
        child.Zoom = parent.Zoom;
    }
}
