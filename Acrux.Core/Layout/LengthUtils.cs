using Acrux.Core.Dom;
using Acrux.Core.Layout.Geometry;

namespace Acrux.Core.Layout;

/// <summary>
/// Length resolution utilities. Mirrors length_utils.cc.
/// Resolves CSS Length values to floats based on constraint space and style.
/// </summary>
public static class LengthUtils
{
    public const float IndefiniteSize = float.NaN;
    public static bool IsIndefinite(float v) => float.IsNaN(v);

    public static float InlineSizeFromAspectRatio(BoxStrut borderPadding, LogicalSize aspectRatio, bool isBorderBox, float blockSize)
    {
        if (aspectRatio.BlockSize <= 0) return 0;
        if (isBorderBox)
            return Math.Max(borderPadding.HorizontalSum, blockSize * aspectRatio.InlineSize / aspectRatio.BlockSize);
        blockSize -= borderPadding.VerticalSum;
        return blockSize * aspectRatio.InlineSize / aspectRatio.BlockSize + borderPadding.HorizontalSum;
    }

    public static float BlockSizeFromAspectRatio(BoxStrut borderPadding, LogicalSize aspectRatio, bool isBorderBox, float inlineSize)
    {
        if (aspectRatio.InlineSize <= 0) return 0;
        if (isBorderBox)
            return Math.Max(borderPadding.VerticalSum, inlineSize * aspectRatio.BlockSize / aspectRatio.InlineSize);
        inlineSize -= borderPadding.HorizontalSum;
        return inlineSize * aspectRatio.BlockSize / aspectRatio.InlineSize + borderPadding.VerticalSum;
    }

    public static float ResolveInlineLength(ConstraintSpace space, ComputedStyle style, BoxStrut borderPadding,
        Func<SizeType, MinMaxSizesResult> minMaxSizesFunc, Length? length, Length? autoLength,
        LengthTypeInternal lengthType = LengthTypeInternal.Main, float overrideAvailableSize = float.NaN)
    {
        if (length == null) return IndefiniteSize;
        if (length is AutoLength && autoLength != null) length = autoLength;

        var availableSize = IsIndefinite(overrideAvailableSize) ? space.AvailableInlineSize : overrideAvailableSize;
        var percentageBase = space.PercentageResolutionInlineSize;

        if (length is PixelLength pl)
        {
            // During a min-content measurement a definite width does not answer the
            // minimum: the minimum is what the content cannot break below, and an
            // explicit width must not override the shrunk constraint space. Returning
            // indefinite here makes the caller fall back to the (1px) available size,
            // which is what lets an empty item's min-content be 0 and so lets a flex
            // item with 'width:200px;flex-shrink:1' shrink (measured against Chrome).
            if (InlineLayoutAlgorithm.InMinContentProbe)
                return IndefiniteSize;
            float value = pl.Value;
            if (style.BoxSizing == BoxSizingType.BorderBox)
                value = Math.Max(borderPadding.HorizontalSum, value);
            else
                value += borderPadding.HorizontalSum;
            return value;
        }

        if (length is PercentLength pcl)
        {
            if (IsIndefinite(percentageBase)) return IndefiniteSize;
            float value = percentageBase * pcl.Value;
            if (style.BoxSizing == BoxSizingType.BorderBox)
                value = Math.Max(borderPadding.HorizontalSum, value);
            else
                value += borderPadding.HorizontalSum;
            return value;
        }

        // calc()/min()/max()/clamp() expressions containing '%' resolve their
        // percentages against the same inline-size base the plain PercentLength
        // path above uses (ToPixels maps the reference onto '%' conversion).
        // This is the box the percentage is a share of, so the expression is priced.
        if (length is MathLength mathLen && mathLen.Expression.Contains('%') && !IsIndefinite(percentageBase))
        {
            // The reference handed to the expression is the percentage base, so the
            // font-relative units inside it must come from the element's own style.
            using var _fontScope = FontUnitContext.Use(style);
            float mvalue = mathLen.ToPixelsAgainstPercentageBase(percentageBase,
                space.RootFontSize, space.ViewportWidth, space.ViewportHeight);
            if (!float.IsNaN(mvalue) && !float.IsInfinity(mvalue))
            {
                if (style.BoxSizing == BoxSizingType.BorderBox)
                    mvalue = Math.Max(borderPadding.HorizontalSum, mvalue);
                else
                    mvalue += borderPadding.HorizontalSum;
                return mvalue;
            }
        }

        // Intrinsic sizing keywords (CSS Sizing 3 §4.2): the value is a content
        // contribution, so it comes from the intrinsic-sizes callback rather than from
        // a unit conversion. The box-sizing correction is deliberately NOT applied —
        // a contribution is already a border box, which is what a reference browser
        // yields as well (b187 §7: 'min-width: max-content' with box-sizing:
        // border-box resolves to the same border box as with content-box).
        if (length is IntrinsicLength keyword)
        {
            var sizes = minMaxSizesFunc(SizeType.Intrinsic).Sizes;
            if (IsIndefinite(sizes.MinSize) || IsIndefinite(sizes.MaxSize)) return IndefiniteSize;
            float available = availableSize;
            if (IsIndefinite(available) || float.IsInfinity(available))
                available = lengthType == LengthTypeInternal.Max ? sizes.MaxSize : sizes.MinSize;
            return keyword.Kind switch
            {
                IntrinsicSizeKind.MinContent => sizes.MinSize,
                IntrinsicSizeKind.MaxContent => sizes.MaxSize,
                _ => Math.Min(Math.Max(sizes.MinSize, available), sizes.MaxSize),
            };
        }

        // Every remaining unit (em/rem/vw/vh/vmin/vmax/ex/ch/cq*/dv*/sv*/lv*/
        // vi/vb/re*/ric/lh/rlh/cap/rcap/math…) resolves through the shared ToPixels
        // with the real root-font-size & viewport carried by the constraint space.
        var fixedPx = TryResolveFixedLength(space, style, borderPadding.HorizontalSum, length);
        if (fixedPx.HasValue) return fixedPx.Value;

        return IndefiniteSize;
    }

    public static float ResolveBlockLength(ConstraintSpace space, ComputedStyle style, BoxStrut borderPadding,
        Length? length, Length? autoLength, LengthTypeInternal lengthType = LengthTypeInternal.Main,
        float overrideAvailableSize = float.NaN, float? overridePercentageResolutionSize = null,
        Func<SizeType, float>? blockSizeFunc = null)
    {
        if (length == null) return IndefiniteSize;
        if (length is AutoLength && autoLength != null) length = autoLength;

        // CSS Sizing 3 §6.2: 'stretch' names the space the containing block has left for this box.
        // Measured in a 300x100 block: the keyword alone gives a 100px border box, 'margin: 10px'
        // takes the margins off it (80px), 'padding: 5px' does not (its border box is still 100 and
        // its content 90), and 'max-height: 40px' cuts it like any other height. An indefinite
        // space has nothing to fill, and the box then lays out as 'auto' does (measured: the same
        // child in an auto-height parent is 0px).
        if (length is SizingKeywordLength sizing && sizing.Keyword == "stretch"
            && lengthType == LengthTypeInternal.Main)
        {
            // The space to fill is the containing block's definite block size — the same base a
            // percentage height is priced against, and indefinite in exactly the same cases
            // (measured: the child of a 100px block fills 100px, the child of an auto-height one
            // stays at its content height).
            float baseBlock = overridePercentageResolutionSize ?? space.PercentageResolutionBlockSize;
            if (IsIndefinite(baseBlock) || float.IsInfinity(baseBlock)) return IndefiniteSize;
            return Math.Max(0f, baseBlock - ComputeMargins(space, style).VerticalSum);
        }

        blockSizeFunc ??= _ => IndefiniteSize;
        var percentageBase = overridePercentageResolutionSize ?? space.PercentageResolutionBlockSize;

        if (length is PixelLength pl)
        {
            float value = pl.Value;
            if (style.BoxSizing == BoxSizingType.BorderBox)
                value = Math.Max(borderPadding.VerticalSum, value);
            else
                value += borderPadding.VerticalSum;
            return value;
        }

        if (length is PercentLength pcl)
        {
            if (IsIndefinite(percentageBase))
                return lengthType == LengthTypeInternal.Main ? blockSizeFunc(SizeType.Content) : IndefiniteSize;
            float value = percentageBase * pcl.Value;
            if (style.BoxSizing == BoxSizingType.BorderBox)
                value = Math.Max(borderPadding.VerticalSum, value);
            else
                value += borderPadding.VerticalSum;
            return value;
        }

        // Intrinsic keywords in the block axis: with a definite inline size the
        // content contributes a single block size, which is what these keywords mean
        // there (CSS Sizing 3 §4.3) — measured on b187 §8, a 120px-wide box with
        // 'height: max-content' gets the same height 'auto' gives it.
        if (length is IntrinsicLength)
            return blockSizeFunc(SizeType.Content);

        // Every remaining unit (em/rem/vw/vh/vmin/vmax/ex/ch/cq*/dv*/sv*/lv*/
        // vi/vb/re*/ric/lh/rlh/cap/rcap/math…) resolves through the shared ToPixels
        // with the real root-font-size & viewport carried by the constraint space.
        if (length is MathLength mathLenB && mathLenB.Expression.Contains('%') && !IsIndefinite(percentageBase))
        {
            using var _fontScope = FontUnitContext.Use(style);
            float mvalue = mathLenB.ToPixelsAgainstPercentageBase(percentageBase,
                space.RootFontSize, space.ViewportWidth, space.ViewportHeight);
            if (!float.IsNaN(mvalue) && !float.IsInfinity(mvalue))
            {
                if (style.BoxSizing == BoxSizingType.BorderBox)
                    mvalue = Math.Max(borderPadding.VerticalSum, mvalue);
                else
                    mvalue += borderPadding.VerticalSum;
                return mvalue;
            }
        }

        var fixedPx = TryResolveFixedLength(space, style, borderPadding.VerticalSum, length);
        if (fixedPx.HasValue) return fixedPx.Value;

        return IndefiniteSize;
    }

    /// <summary>
    /// Resolve any non-auto/non-percentage length (em/rem/vw/vh/vmin/vmax/ex/ch,
    /// container-query units, dynamic viewport units, lh/cap/math units…) through
    /// the shared <see cref="Length.ToPixels"/> implementation using the real
    /// root-font-size &amp; viewport carried by <paramref name="space"/>, then apply
    /// box-sizing correction. Returns null when the unit yields no definite value
    /// on this path (e.g. container units without a query container).
    /// </summary>
    private static float? TryResolveFixedLength(ConstraintSpace space, ComputedStyle style,
        float borderPaddingSum, Length length)
    {
        if (length is AutoLength or PercentLength)
            return null;
        // Both callers have already tried the percentage base they own, so a math expression
        // that reaches here has none: its percentages are a share of a box nobody has measured,
        // and pricing them at the element's font size would answer a number the layout never
        // used. The length is indefinite, which is what leaves a 'calc(100% + 10px)' box to
        // stretch to the available space.
        if (length is MathLength mathNoBase && mathNoBase.Expression.Contains('%'))
            return null;

        float value;
        using (FontUnitContext.Use(style))
            value = length.ToPixels(style.FontSize, space.RootFontSize, space.ViewportWidth, space.ViewportHeight);
        if (float.IsNaN(value) || float.IsInfinity(value))
            return null;

        if (style.BoxSizing == BoxSizingType.BorderBox)
            value = Math.Max(borderPaddingSum, value);
        else
            value += borderPaddingSum;
        return value;
    }

    public static float ResolveMinInlineLength(ConstraintSpace space, ComputedStyle style, BoxStrut borderPadding,
        Func<SizeType, MinMaxSizesResult> minMaxSizesFunc, Length? length, Length? autoLength = null,
        float overrideAvailableSize = float.NaN)
    {
        var result = ResolveInlineLength(space, style, borderPadding, minMaxSizesFunc, length, autoLength, LengthTypeInternal.Min, overrideAvailableSize);
        return IsIndefinite(result) ? borderPadding.HorizontalSum : result;
    }

    public static float ResolveMaxInlineLength(ConstraintSpace space, ComputedStyle style, BoxStrut borderPadding,
        Func<SizeType, MinMaxSizesResult> minMaxSizesFunc, Length? length, float overrideAvailableSize = float.NaN)
    {
        var result = ResolveInlineLength(space, style, borderPadding, minMaxSizesFunc, length, null, LengthTypeInternal.Max, overrideAvailableSize);
        return IsIndefinite(result) ? float.MaxValue : result;
    }

    public static float ResolveMainInlineLength(ConstraintSpace space, ComputedStyle style, BoxStrut borderPadding,
        Func<SizeType, MinMaxSizesResult> minMaxSizesFunc, Length? length, Length? autoLength,
        float overrideAvailableSize = float.NaN)
    {
        return ResolveInlineLength(space, style, borderPadding, minMaxSizesFunc, length, autoLength, LengthTypeInternal.Main, overrideAvailableSize);
    }

    public static float ResolveMinBlockLength(ConstraintSpace space, ComputedStyle style, BoxStrut borderPadding,
        Func<SizeType, float>? blockSizeFunc, Length? length, Length? autoLength = null,
        float overrideAvailableSize = float.NaN, float? overridePercentageResolutionSize = null)
    {
        var result = ResolveBlockLength(space, style, borderPadding, length, autoLength, LengthTypeInternal.Min, overrideAvailableSize, overridePercentageResolutionSize, blockSizeFunc);
        return IsIndefinite(result) ? borderPadding.VerticalSum : result;
    }

    public static float ResolveMaxBlockLength(ConstraintSpace space, ComputedStyle style, BoxStrut borderPadding,
        Length? length, Func<SizeType, float>? blockSizeFunc = null,
        float overrideAvailableSize = float.NaN, float? overridePercentageResolutionSize = null)
    {
        var result = ResolveBlockLength(space, style, borderPadding, length, null, LengthTypeInternal.Max, overrideAvailableSize, overridePercentageResolutionSize, blockSizeFunc);
        return IsIndefinite(result) ? float.MaxValue : result;
    }

    public static float ResolveMainBlockLength(ConstraintSpace space, ComputedStyle style, BoxStrut borderPadding,
        Length? length, Length? autoLength, float intrinsicSize = float.NaN,
        float overrideAvailableSize = float.NaN, float? overridePercentageResolutionSize = null)
    {
        return ResolveBlockLength(space, style, borderPadding, length, autoLength, LengthTypeInternal.Main, overrideAvailableSize, overridePercentageResolutionSize, _ => intrinsicSize);
    }

    public static (float min, float max) ComputeMinMaxBlockSizes(ConstraintSpace space, ComputedStyle style, BoxStrut borderPadding,
        Length? autoMinLength, Func<SizeType, float> blockSizeFunc, float overrideAvailableSize = float.NaN)
    {
        float min = ResolveMinBlockLength(space, style, borderPadding, blockSizeFunc, style.MinHeight, autoMinLength, overrideAvailableSize);
        float max = ResolveMaxBlockLength(space, style, borderPadding, style.MaxHeight, blockSizeFunc, overrideAvailableSize);
        // See ComputeMinMaxInlineSizes: min-height > max-height ignores the max.
        return (min, Math.Max(min, max));
    }

    public static float ComputeBlockSizeForFragment(ConstraintSpace space, ComputedStyle style, BoxStrut borderPadding,
        float intrinsicSize, float inlineSize, float overrideAvailableSize = float.NaN)
    {
        float extent = ResolveMainBlockLength(space, style, borderPadding, style.Height, null, intrinsicSize, overrideAvailableSize);
        if (IsIndefinite(extent)) extent = intrinsicSize;
        if (IsIndefinite(extent)) return IndefiniteSize;

        var (minSize, maxSize) = ComputeMinMaxBlockSizes(space, style, borderPadding, null, _ => intrinsicSize, overrideAvailableSize);
        return Math.Clamp(extent, minSize, maxSize);
    }

    public static float ComputeInlineSizeForFragment(ConstraintSpace space, ComputedStyle style, BoxStrut borderPadding,
        Func<SizeType, MinMaxSizesResult> minMaxSizesFunc)
    {
        float extent = ResolveMainInlineLength(space, style, borderPadding, minMaxSizesFunc, style.Width, null);
        if (IsIndefinite(extent)) extent = space.AvailableInlineSize;
        return extent;
    }

    /// <summary>The border box strut used for layout. CSS 2.1 §8.5.1: a side whose
    /// 'border-style' is none or hidden has a USED width of zero whatever 'border-width'
    /// says, so the stored width alone must not size the box (measured: a 100px box with
    /// 'border: 10px hidden' is still 100px wide, and its border-width computes to 0px).</summary>
    public static BoxStrut ComputeBorders(ComputedStyle style) =>
        new(UsedBorderWidth(style.BorderTopWidth, style.BorderTopStyle),
            UsedBorderWidth(style.BorderRightWidth, style.BorderRightStyle),
            UsedBorderWidth(style.BorderBottomWidth, style.BorderBottomStyle),
            UsedBorderWidth(style.BorderLeftWidth, style.BorderLeftStyle));

    private static float UsedBorderWidth(float width, BorderStyle borderStyle) =>
        borderStyle.IsDrawn() ? width : 0;

    public static BoxStrut ComputePadding(ConstraintSpace space, ComputedStyle style) =>
        new(ResolveInsetSide(style.PaddingTop, space.PercentageResolutionInlineSize, style, space),
            ResolveInsetSide(style.PaddingRight, space.PercentageResolutionInlineSize, style, space),
            ResolveInsetSide(style.PaddingBottom, space.PercentageResolutionInlineSize, style, space),
            ResolveInsetSide(style.PaddingLeft, space.PercentageResolutionInlineSize, style, space));

    public static BoxStrut ComputeMargins(ConstraintSpace space, ComputedStyle style) =>
        new(ResolveInsetSide(style.MarginTop, space.PercentageResolutionInlineSize, style, space),
            ResolveInsetSide(style.MarginRight, space.PercentageResolutionInlineSize, style, space),
            ResolveInsetSide(style.MarginBottom, space.PercentageResolutionInlineSize, style, space),
            ResolveInsetSide(style.MarginLeft, space.PercentageResolutionInlineSize, style, space));

    /// <summary>
    /// One margin or padding side, laid out. The two properties share a rule that no other
    /// length has: a percentage on either axis is a share of the containing block's INLINE size
    /// (CSS 2.1 §8.3, §8.5), and a side that cannot be priced at all contributes nothing rather
    /// than carrying a NaN into the geometry, where it would unmake the whole box.
    /// <paramref name="percentageBase"/> is that inline size as the box that owns the side sees
    /// it — each caller passes its own, because a child's base is its parent's content box and a
    /// parent's base is not its own grandparent's.
    /// </summary>
    public static float ResolveInsetSide(Length length, float percentageBase, ComputedStyle style,
        ConstraintSpace space)
    {
        if (length is AutoLength) return 0;   // CSS 2.1 §10.3.3: the auto margins are settled later
        float baseInline = IsIndefinite(percentageBase) || float.IsInfinity(percentageBase) ? 0 : percentageBase;
        using var _scope = FontUnitContext.Use(style);
        float pixels;
        if (length is PercentLength pct)
            pixels = pct.Value * baseInline;
        else if (length is MathLength math && math.Expression.Contains('%'))
            // 'margin-left: calc(10px + 1%)' of a 400px containing block is 14px: the expression
            // is priced against the same inline size a bare percentage would use.
            pixels = math.ToPixelsAgainstPercentageBase(baseInline, space.RootFontSize,
                space.ViewportWidth, space.ViewportHeight);
        else
            pixels = length.ToPixels(style.FontSize, space.RootFontSize,
                space.ViewportWidth, space.ViewportHeight);
        return float.IsNaN(pixels) || float.IsInfinity(pixels) ? 0 : pixels;
    }

    public static (float min, float max) ComputeMinMaxInlineSizes(ConstraintSpace space, ComputedStyle style, BoxStrut borderPadding,
        Func<SizeType, MinMaxSizesResult> minMaxSizesFunc, Length? autoMinLength = null, float overrideAvailableSize = float.NaN)
    {
        float min = ResolveMinInlineLength(space, style, borderPadding, minMaxSizesFunc, style.MinWidth, autoMinLength, overrideAvailableSize);
        float max = ResolveMaxInlineLength(space, style, borderPadding, minMaxSizesFunc, style.MaxWidth, overrideAvailableSize);
        // CSS 2.1 §10.4: when min-width > max-width the max is ignored, so the
        // pair must stay ordered — otherwise downstream clamps (Math.Clamp with
        // min > max) throw and the box silently disappears.
        return (min, Math.Max(min, max));
    }

    /// <summary>Compute the concrete size for a replaced element given its intrinsic info and the available space.</summary>
    public static PhysicalSize ComputeReplacedSize(IntrinsicSizingInfo intrinsic, ConstraintSpace space, ComputedStyle style,
        BoxStrut borderPadding, float availableInline, float availableBlock)
    {
        float availInline = Math.Max(0, availableInline - borderPadding.HorizontalSum);
        float availBlock = Math.Max(0, availableBlock - borderPadding.VerticalSum);
        var defaultSize = new PhysicalSize(availInline, availBlock);

        // Use explicit width/height from style if provided; otherwise fall back
        // to ConcreteObjectSize (intrinsic sizing).
        float w = style.Width is not AutoLength ? style.Width.ToPixels(style.FontSize, space.RootFontSize, space.ViewportWidth, space.ViewportHeight) : float.NaN;
        float h = style.Height is not AutoLength ? style.Height.ToPixels(style.FontSize, space.RootFontSize, space.ViewportWidth, space.ViewportHeight) : float.NaN;

        // An explicit size on a border-box box already contains its own border and
        // padding (CSS Sizing 3 §4.1). The result of this function is the content
        // box - the caller adds the strut back on - so with box-sizing:border-box
        // the strut has to come off here. Form controls are exactly this case:
        // Chrome gives a submit button width:66px a 66px border box, not 82px.
        if (style.BoxSizing == BoxSizingType.BorderBox)
        {
            if (!float.IsNaN(w)) w = Math.Max(0, w - borderPadding.HorizontalSum);
            if (!float.IsNaN(h)) h = Math.Max(0, h - borderPadding.VerticalSum);
        }

        if (float.IsNaN(w) || float.IsNaN(h))
        {
            var concrete = ReplacedSizeUtils.ConcreteObjectSize(intrinsic, defaultSize);
            if (float.IsNaN(w)) w = concrete.Width;
            if (float.IsNaN(h)) h = concrete.Height;
        }

        var minMax = new MinMaxSizesResult(new MinMaxSizes(w, w));

        // Unit-resolution context: percentage min/max on replaced elements resolve against the
        // CONTAINING BLOCK inline size handed to us (spec), not against whatever
        // percentage base the incoming space happens to carry — anonymous/atomic
        // child spaces can have stale bases (was producing max-width:100% → 8px).
        // 'min-width'/'min-height' start at zero for a replaced box (CSS 2.1 §10.4/§10.7:
        // 'auto' is zero outside the flex/grid automatic-minimum-size rule). The helpers
        // fall back to the border+padding strut when the length is indefinite, and this
        // function's result is the CONTENT box — flooring the content at the strut counted
        // the padding twice (an <input> with 'padding:10px' came out 48 tall where the
        // reference engine gives 1lh + 2p + 2b = 39).
        float minW = style.MinWidth is PercentLength minPct
            ? availableInline * minPct.Value - borderPadding.HorizontalSum
            : style.MinWidth is null or AutoLength
                ? 0f
                : ResolveMinInlineLength(space, style, borderPadding, _ => minMax, style.MinWidth);
        float maxW = style.MaxWidth is PercentLength maxPct
            ? Math.Max(0, availableInline * maxPct.Value - borderPadding.HorizontalSum)
            : ResolveMaxInlineLength(space, style, borderPadding, _ => minMax, style.MaxWidth);
        float minH = style.MinHeight is null or AutoLength
            ? 0f
            : ResolveMinBlockLength(space, style, borderPadding, _ => h, style.MinHeight);
        float maxH = style.MaxHeight is PercentLength maxPctH
            ? Math.Max(0, availableBlock * maxPctH.Value - borderPadding.VerticalSum)
            : ResolveMaxBlockLength(space, style, borderPadding, style.MaxHeight, _ => h);

        // CSS 2.1 §10.4/§10.6.5: min wins when it exceeds max; keep the pair
        // ordered so Math.Clamp below cannot throw.
        maxW = Math.Max(maxW, minW);
        maxH = Math.Max(maxH, minH);
        w = Math.Clamp(w, minW, maxW);
        h = Math.Clamp(h, minH, maxH);
        return new PhysicalSize(w, h);
    }
}

public enum SizeType { Content, Intrinsic }
public enum LengthTypeInternal { Min, Main, Max }

public struct MinMaxSizesResult
{
    public MinMaxSizes Sizes { get; set; }
    public bool DependsOnBlockConstraints { get; set; }
    public MinMaxSizesResult(MinMaxSizes sizes, bool dependsOnBlockConstraints = false) { Sizes = sizes; DependsOnBlockConstraints = dependsOnBlockConstraints; }
}