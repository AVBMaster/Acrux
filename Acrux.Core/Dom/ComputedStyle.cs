using SkiaSharp;
using Acrux.Core.Css;

namespace Acrux.Core.Dom;

public abstract class Length
{
    public abstract float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight);

    /// <summary>The container-query base (inline, block) the ambient container publishes, falling
    /// back to the viewport when no ancestor establishes a container — which is what an uncontained
    /// element's container is (CSS Containment 3 §8).</summary>
    internal static (float Inline, float Block) ContainerSize(float viewportWidth, float viewportHeight)
    {
        var c = ContainerUnitContext.Current;
        if (c is { } s) return (s.InlineSize, s.BlockSize);
        return (viewportWidth, viewportHeight);
    }

    /// <summary>
    /// Metrics of the element currently being resolved, when a font-relative
    /// unit (ch/ex/cap/ic/lh…) needs real glyph dimensions. Null outside a
    /// <see cref="FontUnitContext.Scope"/>, where callers fall back to the
    /// size-based approximation.
    /// </summary>
    protected static Acrux.Core.Fonts.FontMetrics? CurrentFontMetrics()
    {
        var style = FontUnitContext.Current;
        return style != null && style.FontSize > 0
            ? Acrux.Core.Fonts.FontMetricsProvider.GetForStyle(style)
            : null;
    }

    public static Length Parse(string value)
    {
        if (string.IsNullOrEmpty(value) || value == "auto" || value == "inherit" || value == "initial")
            return AutoLength.Instance;

        value = value.Trim();
        if (value.Equals("max-content", StringComparison.OrdinalIgnoreCase))
            return new IntrinsicLength(IntrinsicSizeKind.MaxContent);
        if (value.Equals("min-content", StringComparison.OrdinalIgnoreCase))
            return new IntrinsicLength(IntrinsicSizeKind.MinContent);
        if (value.Equals("fit-content", StringComparison.OrdinalIgnoreCase))
            return new IntrinsicLength(IntrinsicSizeKind.FitContent);

        try
        {
            // Check longest units first to avoid false matches. A dimension's unit is
            // ASCII case-insensitive (CSS Values 3 §6.7), so '10PX' and '1Q' are the same
            // lengths as '10px' and '1q' — and every factor below is the exact one the
            // reference engine uses, because a computed length is printed to six
            // significant digits and a rounded factor shows up there ('1.5cm' is
            // '56.6929px', not '56.693px').
            if (HasUnit(value, "cqmin"))
                return new CqMinLength(SafeFloat(value[..^5]));
            if (HasUnit(value, "cqmax"))
                return new CqMaxLength(SafeFloat(value[..^5]));
            if (HasUnit(value, "cqw"))
                return new CqWLength(SafeFloat(value[..^3]));
            if (HasUnit(value, "cqh"))
                return new CqHLength(SafeFloat(value[..^3]));
            if (HasUnit(value, "cqi"))
                return new CqILength(SafeFloat(value[..^3]));
            if (HasUnit(value, "cqb"))
                return new CqBLength(SafeFloat(value[..^3]));
            if (HasUnit(value, "dvw"))
                return new DVwLength(SafeFloat(value[..^3]));
            if (HasUnit(value, "dvh"))
                return new DVhLength(SafeFloat(value[..^3]));
            if (HasUnit(value, "svw"))
                return new SVwLength(SafeFloat(value[..^3]));
            if (HasUnit(value, "svh"))
                return new SVhLength(SafeFloat(value[..^3]));
            if (HasUnit(value, "lvw"))
                return new LVwLength(SafeFloat(value[..^3]));
            if (HasUnit(value, "lvh"))
                return new LVhLength(SafeFloat(value[..^3]));
            if (HasUnit(value, "vmin"))
                return new VminLength(SafeFloat(value[..^4]));
            if (HasUnit(value, "vmax"))
                return new VmaxLength(SafeFloat(value[..^4]));
            if (HasUnit(value, "vw"))
                return new VwLength(SafeFloat(value[..^2]));
            if (HasUnit(value, "vh"))
                return new VhLength(SafeFloat(value[..^2]));
            if (HasUnit(value, "vi"))
                return new ViLength(SafeFloat(value[..^2]));
            if (HasUnit(value, "vb"))
                return new VbLength(SafeFloat(value[..^2]));
            if (HasUnit(value, "rem"))
                return new RemLength(SafeFloat(value[..^3]));
            if (HasUnit(value, "rex"))
                return new RexLength(SafeFloat(value[..^3]));
            if (HasUnit(value, "ric"))
                return new RicLength(SafeFloat(value[..^3]));
            if (HasUnit(value, "rlh"))
                return new RlhLength(SafeFloat(value[..^3]));
            if (HasUnit(value, "cap"))
                return new CapLength(SafeFloat(value[..^3]));
            if (HasUnit(value, "rcap"))
                return new RcapLength(SafeFloat(value[..^4]));
            if (HasUnit(value, "lh"))
                return new LhLength(SafeFloat(value[..^2]));
            if (HasUnit(value, "px"))
                return new PixelLength(SafeFloat(value[..^2]));
            if (HasUnit(value, "em"))
                return new EmLength(SafeFloat(value[..^2]));
            if (HasUnit(value, "ex"))
                return new ExLength(SafeFloat(value[..^2]));
            if (HasUnit(value, "ch"))
                return new ChLength(SafeFloat(value[..^2]));
            if (value.EndsWith("%", StringComparison.Ordinal))
                return new PercentLength(SafeFloat(value[..^1]) / 100f);
            // The absolute units all go through the inch, and the inch is 96px (CSS Values 3
            // §6.7). They are one table rather than six numbers written where they are used,
            // because a computed length is printed to six significant digits and a rounded
            // factor shows up there: '1.5cm' is '56.6929px', not '56.693px'.
            foreach (var (unit, perUnit) in AbsoluteUnits)
                if (HasUnit(value, unit))
                    return new PixelLength((float)(SafeFloat(value[..^unit.Length]) * perUnit));
            if (HasUnit(value, "ic"))
                return new IcLength(SafeFloat(value[..^2]));
            // A &lt;length&gt; may drop its unit only when it is zero (CSS Values 3 §8.6), and a
            // signed or written-out zero is still that same zero: '-0', '+0', '0.0' and '0e7' are
            // all 0px. Anything else that is only a number is not a length.
            if (IsBareZero(value))
                return new PixelLength(0);

            if (value.StartsWith("calc(", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("min(", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("max(", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("clamp(", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("fit-content(", StringComparison.OrdinalIgnoreCase))
            {
                return new MathLength(value);
            }
        }
        catch (FormatException)
        {
            // Gracefully handle malformed CSS values - return auto instead of crashing
        }
        catch (OverflowException)
        {
            // Handle extremely large/small values
        }

        return AutoLength.Instance;
    }

    /// <summary>True when <paramref name="value"/> ends in the dimension unit
    /// <paramref name="unit"/>, whose matching is ASCII case-insensitive and which has to
    /// have something in front of it — the unit alone is not a length.</summary>
    private static bool HasUnit(string value, string unit)
        => value.Length > unit.Length && value.EndsWith(unit, StringComparison.OrdinalIgnoreCase);

    /// <summary>The seven absolute length units and their pixels per unit, all of them defined
    /// through the inch and the inch defined as 96px (CSS Values 3 §6.7). <c>q</c> is last so a
    /// longer suffix is never cut short of it. <see cref="CssFunctionEvaluator"/>, the media
    /// query evaluator and the filter parser read this same table, which is the only way a bare
    /// '1cm', a 'calc(1cm)' and a 'blur(1cm)' can be made to answer one number. The factors are
    /// doubles: written as integer divisions, <c>96 / 72</c> is the number 1 and a point is priced
    /// at a pixel.</summary>
    public static readonly (string Unit, double PixelsPerUnit)[] AbsoluteUnits =
    [
        ("pt", 96.0 / 72.0),
        ("pc", 16.0),
        ("in", 96.0),
        ("cm", 96.0 / 2.54),
        ("mm", 96.0 / 25.4),
        ("q", 96.0 / 101.6),
    ];

    /// <summary>Pixels per unit for an absolute unit name, which has to be lowercase — the caller
    /// has already folded a CSS keyword's case. False for a font- or viewport-relative unit.</summary>
    public static bool TryAbsoluteUnitPixels(string lowerUnit, out double pixelsPerUnit)
    {
        foreach (var entry in AbsoluteUnits)
            if (entry.Unit == lowerUnit)
            {
                pixelsPerUnit = entry.PixelsPerUnit;
                return true;
            }
        pixelsPerUnit = 0;
        return false;
    }

    /// <summary>True for a token that is nothing but a CSS number whose value is zero.</summary>
    private static bool IsBareZero(string value)
    {
        if (value.Length == 0 || value.Length > 8) return false;
        if (!float.TryParse(value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var number)) return false;
        return number == 0f;
    }

    private static float SafeFloat(string s)
    {
        s = s.Trim();
        if (float.TryParse(s, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var result))
            return result;
        return 0f;
    }

    public static bool TryParse(string value, out Length length)
    {
        var parsed = Parse(value);
        if (!IsLengthValue(value, parsed))
        {
            length = AutoLength.Instance;
            return false;
        }
        length = parsed;
        return true;
    }

    /// <summary>True when the token really carries a length value, which is what
    /// shorthand grammars need to tell a &lt;length&gt; apart from a keyword or a
    /// &lt;color&gt; (CSS Values 3 §6). <see cref="Parse"/> is deliberately lenient
    /// — anything unrecognised degrades to 'auto' and 'fiftyem' becomes 0em — so
    /// neither Parse nor the (historically always-true) TryParse can classify.</summary>
    public static bool IsLength(string? value)
        => !string.IsNullOrWhiteSpace(value) && IsLengthValue(value, Parse(value));

    private static bool IsLengthValue(string? value, Length parsed)
    {
        switch (parsed)
        {
            // 'max-content', 'calc()' and friends are legitimate length values.
            case IntrinsicLength:
            case MathLength:
                return true;
            case AutoLength:
                var keyword = value?.Trim() ?? string.Empty;
                return keyword is "auto" or "inherit" or "initial";
        }

        // A concrete length unit was matched; make sure the leading numeric
        // component actually parses, otherwise 'red' / 'fiftyem' look like lengths.
        var s = value!.Trim();
        int i = 0;
        if (s[i] is '+' or '-') i++;
        int start = i;
        while (i < s.Length && (char.IsAsciiDigit(s[i]) || s[i] == '.')) i++;
        return i > start
            && float.TryParse(s[..i], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out _);
    }
    /// <summary>'font-size' absolute keywords, expressed as ratios of the user
    /// default (medium). CSS Fonts 4 §7.1; matches the table every engine ships
    /// (9 / 10 / 13.33 / 16 / 18 / 24 / 32 / 48 for a 16px medium).</summary>
    public const float FontSizeMedium = 16f;

    /// <summary>The viewport a font size is measured against when the caller has none: the
    /// same 1024×768 the cascade state and <c>MediaQueryEnvironment</c> assume. Without it a
    /// viewport unit would be priced at nothing and the text would vanish.</summary>
    private const float DefaultViewportWidth = 1024f;
    private const float DefaultViewportHeight = 768f;

    /// <summary>Resolves a 'font-size' token to px. The unit part goes through the one length
    /// parser the engine has, because 'font-size' used to carry its own table: it had no
    /// viewport units at all, and a '5vh' on the root element was a fraction of 16px rather
    /// than a fraction of the viewport height (measured: '5vh' is <c>38.4px</c> on a 768px
    /// viewport, not <c>0.8px</c>). A percentage is relative to the parent's font size, and so
    /// is 'em', which is what the reference argument carries (CSS Fonts 4 §7.1).</summary>
    public static float ParseFontSize(string value, float parentFontSize,
        float rootFontSize = FontSizeMedium, float viewportWidth = 0f, float viewportHeight = 0f)
    {
        value = value?.Trim() ?? "";
        if (IsLength(value))
        {
            float px = Parse(value).ToPixels(parentFontSize,
                rootFontSize > 0 ? rootFontSize : FontSizeMedium,
                viewportWidth > 0 ? viewportWidth : DefaultViewportWidth,
                viewportHeight > 0 ? viewportHeight : DefaultViewportHeight);
            if (!float.IsNaN(px) && px >= 0) return px;
        }
        // A unitless number is not a valid CSS font size, but pages write one and treating it
        // as px is what every engine has done for years; a bare zero still has to stay zero.
        if (float.TryParse(value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var bare))
            return bare > 0 ? bare : bare == 0 ? 0f : parentFontSize;

        float medium = FontSizeMedium;
        return value.ToLowerInvariant() switch
        {
            "xx-small" => medium * 9f / 16f,
            "x-small" => medium * 10f / 16f,
            "small" => medium * 13.3333f / 16f,
            "medium" => medium,
            "large" => medium * 18f / 16f,
            "x-large" => medium * 24f / 16f,
            "xx-large" => medium * 32f / 16f,
            "xxx-large" => medium * 48f / 16f,
            "larger" => parentFontSize * 1.2f,
            "smaller" => parentFontSize / 1.2f,
            _ => parentFontSize,
        };
    }

    private static bool TryLength(string value, string unit, out float number)
    {
        number = 0;
        if (unit.Length == 0 || !value.EndsWith(unit, StringComparison.OrdinalIgnoreCase))
            return false;
        return float.TryParse(value[..^unit.Length].Trim(), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out number) && value.Length > unit.Length;
    }

    public static float ToPixelsOrDefault(Length length, float defaultValue = 0, float viewportWidth = 0, float viewportHeight = 0)
    {
        if (length == null) return defaultValue;
        if (length is PixelLength p) return p.Value;
        if (length is EmLength e)
        {
            var reference = defaultValue > 0 ? defaultValue : 16f;
            return e.Value * reference;
        }
        if (length is RemLength r)
        {
            var root = defaultValue > 0 ? defaultValue : 16f;
            return r.Value * root;
        }
        if (length is PercentLength perc)
        {
            var reference = defaultValue > 0 ? defaultValue : 0f;
            return perc.Value * reference;
        }
        if (length is MathLength ml)
        {
            var reference = defaultValue > 0 ? defaultValue : 16f;
            return ml.ToPixels(reference, 16, viewportWidth, viewportHeight);
        }
        return defaultValue;
    }
}

public class AutoLength : Length
{
    public static readonly AutoLength Instance = new();
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => float.NaN;
    public override string ToString() => "auto";
}

/// <summary>A sizing keyword that constrains nothing, so layout treats it exactly as it treats
/// 'auto' — which is why this is an <see cref="AutoLength"/> and not a sibling of it. What it is
/// not is the word 'auto': the computed surface answers the keyword the page wrote, and the
/// reference engine answers 'none' for a maximum with no maximum and 'stretch' for a minimum or
/// maximum that means the free space (measured: 'max-width: none' computes 'none' where
/// 'min-width: none' is dropped, 'min-height: stretch' computes 'stretch' where
/// '-webkit-fill-available' computes the same 'stretch').</summary>
public class SizingKeywordLength : AutoLength
{
    public string Keyword { get; }
    public SizingKeywordLength(string keyword) => Keyword = keyword;
    public override string ToString() => Keyword;

    /// <summary>The sizing keywords that mean the same thing to layout but not to the computed
    /// surface, and the word each one answers with. 'none' keeps its own; the two spellings of
    /// "the free space" both print 'stretch' (measured).</summary>
    public static SizingKeywordLength? For(string value) => value.Trim().ToLowerInvariant() switch
    {
        "none" => new SizingKeywordLength("none"),
        "stretch" => new SizingKeywordLength("stretch"),
        "-webkit-fill-available" => new SizingKeywordLength("stretch"),
        _ => null,
    };
}

public enum IntrinsicSizeKind { MaxContent, MinContent, FitContent }

/// <summary>`width/height: max-content | min-content | fit-content` (CSS Sizing 3 §4).
/// Resolves from the box's own intrinsic contributions, so it carries no length.</summary>
public class IntrinsicLength : Length
{
    public IntrinsicSizeKind Kind { get; }
    public IntrinsicLength(IntrinsicSizeKind kind) => Kind = kind;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => float.NaN;
    public override string ToString() => Kind switch
    {
        IntrinsicSizeKind.MaxContent => "max-content",
        IntrinsicSizeKind.MinContent => "min-content",
        _ => "fit-content",
    };
}

public class PixelLength : Length
{
    public float Value { get; }
    public PixelLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => Value;
    public override string ToString() => $"{Value}px";
}

/// <summary>A 'calc-size()' whose basis is 'auto' or 'stretch', so its size is only known once
/// layout has run. The call is carried whole rather than resolved: its constant terms are priced in
/// the element's own font at apply time and the word 'size' stays a term, and the property's own
/// printer spells it back (measured: 'min-height: calc-size(auto, size + 1em)' computes
/// 'calc-size(auto, 16px + size)'). The axes whose size an empty box takes from its content answer
/// a number instead (measured: the same call on 'width' computes '616px' for a 600px box).</summary>
public class CalcSizeLength : AutoLength
{
    public string Basis { get; }
    public string Expression { get; }
    public CalcSizeLength(string basis, string expression)
    {
        Basis = basis;
        Expression = expression;
    }
    public override string ToString() => $"calc-size({Basis}, {Expression})";
}

public class EmLength : Length
{
    public float Value { get; }
    public EmLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => Value * reference;
    public override string ToString() => $"{Value}em";
}

public class RemLength : Length
{
    public float Value { get; }
    public RemLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => Value * rootFontSize;
    public override string ToString() => $"{Value}rem";
}

public class PercentLength : Length
{
    public float Value { get; }
    public PercentLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => Value * reference;
    public override string ToString() => $"{Value * 100}%";
}

/// <summary>An offset measured inwards from the far edge of the box — the &lt;length&gt; of the
/// 'right 10px' / 'bottom 20px' form of &lt;position&gt; (CSS Position 3 §5.2). It resolves against
/// the same free space a percentage does, and the reference engine reports it as the arithmetic
/// it is: 'calc(100% - 10px)'. A percentage in that position is folded onto the near edge while
/// it is still a fraction ('right 10%' is '90%'), so it never reaches this type.</summary>
public class FarEdgeLength : Length
{
    public Length Offset { get; }
    public FarEdgeLength(Length offset) => Offset = offset;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
        => reference - Offset.ToPixels(reference, rootFontSize, viewportWidth, viewportHeight);
    public override string ToString() => $"calc(100% - {Offset})";
}

public class VwLength : Length
{
    public float Value { get; }
    public VwLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => Value * viewportWidth / 100f;
    public override string ToString() => $"{Value}vw";
}

public class VhLength : Length
{
    public float Value { get; }
    public VhLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => Value * viewportHeight / 100f;
    public override string ToString() => $"{Value}vh";
}

public class VminLength : Length
{
    public float Value { get; }
    public VminLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => Value * Math.Min(viewportWidth, viewportHeight) / 100f;
    public override string ToString() => $"{Value}vmin";
}

public class VmaxLength : Length
{
    public float Value { get; }
    public VmaxLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => Value * Math.Max(viewportWidth, viewportHeight) / 100f;
    public override string ToString() => $"{Value}vmax";
}

public class ExLength : Length
{
    public float Value { get; }
    public ExLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
    {
        var m = CurrentFontMetrics();
        return Value * (m?.XHeight ?? reference * 0.5f);
    }
    public override string ToString() => $"{Value}ex";
}

public class ChLength : Length
{
    public float Value { get; }
    public ChLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
    {
        // 'ch' is the advance of the '0' glyph (CSS Values 4 §6.3).
        var m = CurrentFontMetrics();
        return Value * (m?.ZeroWidth ?? reference * 0.5f);
    }
    public override string ToString() => $"{Value}ch";
}

public class IcLength : Length
{
    public float Value { get; }
    public IcLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
    {
        // 'ic' is the advance of '水' in the element's font; 1em is the
        // fallback for fonts without the metric (CSS Values 4 §6.3).
        var m = CurrentFontMetrics();
        float ic = m?.IdeographicWidth ?? 0f;
        return Value * (ic > 0 ? ic : reference);
    }
    public override string ToString() => $"{Value}ic";
}

// Container query units. Each reads the nearest container's inline/block size through the
// ambient ContainerUnitContext (CSS Containment 3 §8); with no container in scope they fall
// back to the viewport, which is what an uncontained element's container is.
public class CqWLength : Length
{
    public float Value { get; }
    public CqWLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
        => Value * ContainerSize(viewportWidth, viewportHeight).Inline / 100f;
    public override string ToString() => $"{Value}cqw";
}

public class CqHLength : Length
{
    public float Value { get; }
    public CqHLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
        => Value * ContainerSize(viewportWidth, viewportHeight).Block / 100f;
    public override string ToString() => $"{Value}cqh";
}

public class CqILength : Length
{
    public float Value { get; }
    public CqILength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
        => Value * ContainerSize(viewportWidth, viewportHeight).Inline / 100f;
    public override string ToString() => $"{Value}cqi";
}

public class CqBLength : Length
{
    public float Value { get; }
    public CqBLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
        => Value * ContainerSize(viewportWidth, viewportHeight).Block / 100f;
    public override string ToString() => $"{Value}cqb";
}

public class CqMinLength : Length
{
    public float Value { get; }
    public CqMinLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
    {
        var (a, b) = ContainerSize(viewportWidth, viewportHeight);
        return Value * Math.Min(a, b) / 100f;
    }
    public override string ToString() => $"{Value}cqmin";
}

public class CqMaxLength : Length
{
    public float Value { get; }
    public CqMaxLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
    {
        var (a, b) = ContainerSize(viewportWidth, viewportHeight);
        return Value * Math.Max(a, b) / 100f;
    }
    public override string ToString() => $"{Value}cqmax";
}

// Dynamic viewport units
public class DVwLength : Length
{
    public float Value { get; }
    public DVwLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => Value * viewportWidth / 100f;
    public override string ToString() => $"{Value}dvw";
}

public class DVhLength : Length
{
    public float Value { get; }
    public DVhLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => Value * viewportHeight / 100f;
    public override string ToString() => $"{Value}dvh";
}

// Small viewport units
public class SVwLength : Length
{
    public float Value { get; }
    public SVwLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => Value * viewportWidth / 100f;
    public override string ToString() => $"{Value}svw";
}

public class SVhLength : Length
{
    public float Value { get; }
    public SVhLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => Value * viewportHeight / 100f;
    public override string ToString() => $"{Value}svh";
}

// Large viewport units
public class LVwLength : Length
{
    public float Value { get; }
    public LVwLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => Value * viewportWidth / 100f;
    public override string ToString() => $"{Value}lvw";
}

public class LVhLength : Length
{
    public float Value { get; }
    public LVhLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => Value * viewportHeight / 100f;
    public override string ToString() => $"{Value}lvh";
}

// Inline/block-axis viewport units (vi = viewport inline, vb = viewport block)
public class ViLength : Length
{
    public float Value { get; }
    public ViLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => Value * viewportWidth / 100f;
    public override string ToString() => $"{Value}vi";
}

public class VbLength : Length
{
    public float Value { get; }
    public VbLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight) => Value * viewportHeight / 100f;
    public override string ToString() => $"{Value}vb";
}

// Font-relative units
public class RexLength : Length
{
    public float Value { get; }
    public RexLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
    {
        var m = CurrentFontMetrics();
        return Value * (m?.XHeight ?? rootFontSize * 0.5f);
    }
    public override string ToString() => $"{Value}rex";
}

public class RicLength : Length
{
    public float Value { get; }
    public RicLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
    {
        // 'ric' is the root font's ideographic advance; the root font family is
        // not reachable from here and CJK fonts use an exactly-1em advance.
        return Value * rootFontSize;
    }
    public override string ToString() => $"{Value}ric";
}

public class LhLength : Length
{
    public float Value { get; }
    public LhLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
    {
        var style = FontUnitContext.Current;
        return Value * (style != null && style.FontSize > 0
            ? Acrux.Core.Fonts.LineBoxMetrics.GetLineHeight(style)
            : reference);
    }
    public override string ToString() => $"{Value}lh";
}

public class RlhLength : Length
{
    public float Value { get; }
    public RlhLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
    {
        var style = FontUnitContext.Current;
        return Value * (style != null && style.FontSize > 0
            ? Acrux.Core.Fonts.LineBoxMetrics.GetLineHeight(style)
            : rootFontSize);
    }
    public override string ToString() => $"{Value}rlh";
}

public class CapLength : Length
{
    public float Value { get; }
    public CapLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
    {
        var m = CurrentFontMetrics();
        return Value * (m?.CapHeight ?? reference * 0.7f);
    }
    public override string ToString() => $"{Value}cap";
}

public class RcapLength : Length
{
    public float Value { get; }
    public RcapLength(float value) => Value = value;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
    {
        var m = CurrentFontMetrics();
        return Value * (m?.CapHeight ?? rootFontSize * 0.7f);
    }
    public override string ToString() => $"{Value}rcap";
}

public class MathLength : Length
{
    public string Expression { get; }
    public MathLength(string expression) => Expression = expression;
    public override float ToPixels(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
    {
        // 'reference' is the percentage base here; font-relative units come from the
        // ambient FontUnitContext, and percentages from the base published below.
        using var _pct = CssFunctionEvaluator.UsePercentageBase(reference);
        return Evaluate(reference, rootFontSize, viewportWidth, viewportHeight);
    }

    /// <summary>The expression worked out in a context that OWNS the base its percentages are a
    /// share of — the containing block for a box size, the containing block's inline size for a
    /// margin or padding (CSS 2.1 §8.3, §8.5). <see cref="ToPixels"/> hands its first argument to
    /// the percentage as well, but a great many of its callers pass a FONT size there, because that
    /// is what an 'em' in the expression needs; for those callers an expression that mixes a
    /// percentage with a length must stay unsolved rather than answer a number no box was ever
    /// measured in. This is the one entry point that says the number in front of it is a box, and
    /// the only way a 'calc(100% - 10px)' can be laid out at all (measured: a 400px-wide block with
    /// 'width: calc(100% - 10px)' is 390px wide, and 'calc(1px + 1%)' of the same block is 5px).</summary>
    public float ToPixelsAgainstPercentageBase(float percentageBase, float rootFontSize,
        float viewportWidth, float viewportHeight)
    {
        // Nothing to price, or no box to price it against: an expression with no '%' resolves
        // the same either way, and one whose base is indefinite has to stay indefinite rather
        // than answer a number invented for the percentage.
        if (!Expression.Contains('%')
            || float.IsNaN(percentageBase) || float.IsInfinity(percentageBase) || percentageBase <= 0)
            return ToPixels(percentageBase, rootFontSize, viewportWidth, viewportHeight);
        using var _pct = CssFunctionEvaluator.UsePercentageBase(percentageBase, priced: true);
        return Evaluate(percentageBase, rootFontSize, viewportWidth, viewportHeight);
    }

    private float Evaluate(float reference, float rootFontSize, float viewportWidth, float viewportHeight)
    {
        var evaluated = CssFunctionEvaluator.Evaluate(Expression, null, reference, rootFontSize, viewportWidth, viewportHeight, forceMath: true);
        if (evaluated.EndsWith("px") && float.TryParse(evaluated[..^2], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var epx))
            return epx;
        return float.NaN;
    }
    public override string ToString() => Expression;
}

public class ComputedStyle
{
    /// <summary>
    /// The computed -webkit-box-reflect value, if set. Mirrors StyleReflection
    /// in core/style/style_reflection.h.
    /// </summary>
    public StyleReflection? BoxReflect { get; set; }
    // Custom property names are case-sensitive (CSS Variables 1 §3): '--X' and '--x' are two
    // different names, so '--X: red' does not answer 'var(--x)' (measured: the reference engine
    // computes the initial colour there).
    private readonly Dictionary<string, string> _customProperties = new(StringComparer.Ordinal);

    /// <summary>
    /// The values of properties the reference engine declares and this engine has no behaviour for
    /// — the legacy <c>-webkit-</c> spellings of the old box model, the mask border and the text
    /// paint pair. They change nothing about a box, which is exactly why they need a place of their
    /// own: a computed style still has to answer them, and what it answers is the value the page
    /// wrote (measured: '-webkit-box-flex: 3' computes to '3', and with no declaration at all to the
    /// initial the reference engine reports for that property). They are kept apart from custom
    /// properties because var() reads that map and must not find a property name in it.
    /// </summary>
    private readonly Dictionary<string, string> _declaredOnlyValues = new(StringComparer.OrdinalIgnoreCase);

    public void SetDeclaredOnlyValue(string name, string value) => _declaredOnlyValues[name] = value;
    public string? GetDeclaredOnlyValue(string name) => _declaredOnlyValues.GetValueOrDefault(name);
    public void RemoveDeclaredOnlyValue(string name) => _declaredOnlyValues.Remove(name);
    public IEnumerable<KeyValuePair<string, string>> GetDeclaredOnlyValues() => _declaredOnlyValues;

    public void SetCustomProperty(string name, string value) => _customProperties[name] = value;
    /// <summary>The custom property's computed value: what the element wrote, or — for a property
    /// an @property rule registered — that rule's initial-value when nothing wrote it (CSS
    /// Properties 5 §3.2, measured: '--registered: 10px' answers '10px'). Inheritance of an
    /// unwritten custom property is handled by the cascade (CSS Variables 1 §3.1: custom
    /// properties inherit), which copies the parent's value onto the child in CssInheritance.</summary>
    public string? GetCustomProperty(string name)
    {
        var local = _customProperties.GetValueOrDefault(name);
        if (local != null) return local;
        return Acrux.Core.Css.CssFunctionEvaluator.GetCustomProperty(name);
    }
    public bool HasCustomProperty(string name) => _customProperties.ContainsKey(name);
    public IEnumerable<KeyValuePair<string, string>> GetAllCustomProperties() => _customProperties;
    public Length Width { get; set; } = AutoLength.Instance;
    public Length Height { get; set; } = AutoLength.Instance;
    public Length Top { get; set; } = AutoLength.Instance;
    public Length Left { get; set; } = AutoLength.Instance;
    public Length Right { get; set; } = AutoLength.Instance;
    public Length Bottom { get; set; } = AutoLength.Instance;

    public Length MarginTop { get; set; } = new PixelLength(0);
    public Length MarginBottom { get; set; } = new PixelLength(0);
    public Length MarginLeft { get; set; } = new PixelLength(0);
    public Length MarginRight { get; set; } = new PixelLength(0);

    public Length PaddingTop { get; set; } = new PixelLength(0);
    public Length PaddingBottom { get; set; } = new PixelLength(0);
    public Length PaddingLeft { get; set; } = new PixelLength(0);
    public Length PaddingRight { get; set; } = new PixelLength(0);

    public float BorderTopWidth { get; set; }
    public float BorderBottomWidth { get; set; }
    public float BorderLeftWidth { get; set; }
    public float BorderRightWidth { get; set; }
    /// <summary>Which of the four border widths and the outline width a declaration
    /// actually wrote. Their initial value is 'medium', but a box that never mentions
    /// borders must take no space for them, so the widths start at zero and StyleAdjuster
    /// substitutes medium once a visible border style is known (CSS Backgrounds 3 §4).</summary>
    public uint AuthoredWidthSlots { get; set; }
    public SKColor BorderTopColor { get; set; } = SKColors.Black;
    public SKColor BorderBottomColor { get; set; } = SKColors.Black;
    public SKColor BorderLeftColor { get; set; } = SKColors.Black;
    public SKColor BorderRightColor { get; set; } = SKColors.Black;
    public BorderStyle BorderTopStyle { get; set; } = BorderStyle.None;
    public BorderStyle BorderBottomStyle { get; set; } = BorderStyle.None;
    public BorderStyle BorderLeftStyle { get; set; } = BorderStyle.None;
    public BorderStyle BorderRightStyle { get; set; } = BorderStyle.None;
    public float BorderTopLeftRadius { get; set; }
    public float BorderTopRightRadius { get; set; }
    public float BorderBottomLeftRadius { get; set; }
    public float BorderBottomRightRadius { get; set; }
    // Elliptical radii keep the vertical radius separately; both halves share the
    // same encoding (percentages stored negated, resolved against the box at paint).
    public float BorderTopLeftRadiusY { get; set; }
    public float BorderTopRightRadiusY { get; set; }
    public float BorderBottomLeftRadiusY { get; set; }
    public float BorderBottomRightRadiusY { get; set; }
    // The curve each corner takes (CSS Borders 4 §5), top-left, top-right, bottom-left, bottom-right.
    public CornerShape CornerTopLeftShape { get; set; } = CornerShape.Round;
    public CornerShape CornerTopRightShape { get; set; } = CornerShape.Round;
    public CornerShape CornerBottomLeftShape { get; set; } = CornerShape.Round;
    public CornerShape CornerBottomRightShape { get; set; } = CornerShape.Round;

    public DisplayType Display { get; set; } = DisplayType.Block;
    public PositionType Position { get; set; } = PositionType.Static;
    public FloatType Float { get; set; } = FloatType.None;
    public ClearType Clear { get; set; } = ClearType.None;

    public string FontFamily { get; set; } = Fonts.FontManager.StandardFontFamily;
    public float FontSize { get; set; } = 16;
    /// <summary>The viewport this style was computed against, recorded by the resolver that
    /// produced it. A viewport-relative length loses its unit at computed-value time in every
    /// property that carries one: 'blur(10vh)', 'translate(50vw)', 'background-position: 10vw'
    /// and a 'font-size: 2vh' all answer in pixels of the viewport, not of the box (measured on
    /// a 445x481 window: 48.1px, 222.5px, 44.5px and 9.62px). Without the number the cascade
    /// had, every one of those printers says '0px'.
    /// A property the layout already resolves has its own route to the viewport and is not
    /// affected; zero here means no viewport was given, which leaves a caller's argument in
    /// charge.</summary>
    public float ComputedViewportWidth { get; set; }
    public float ComputedViewportHeight { get; set; }
    /// <summary>The root element's computed font size, recorded by the resolver that produced this
    /// style. A 'rem' is a share of the ROOT's font (CSS Values 4 §6.3), not of the font of the
    /// element that wrote it, so every printer that prices a length needs the number the document
    /// started with: measured, a box of <c>font: 14px</c> inside a 16px root computes
    /// <c>stroke-width: 1rem</c> as 16px and <c>1em</c> as 14px. Zero means the resolver never said,
    /// which leaves a caller's own argument in charge.</summary>
    public float RootFontSize { get; set; }
    /// <summary>The number a 'rem' on this element is a share of, ready to hand to a length
    /// resolution: the root's font once the resolver has recorded it, and the initial 16px before
    /// that. Passing <see cref="FontSize"/> here instead — which is what several applier sites did —
    /// quietly prices '1rem' as '1em' (CSS Values 4 §6.3, measured: a 14px box inside a 16px root
    /// computes 'margin-left: 1rem' as 16px).</summary>
    public float RootFontSizeOrInitial => RootFontSize > 0 ? RootFontSize : Length.FontSizeMedium;
    /// <summary>True while 'font-size' has never been given a real value anywhere up
    /// the chain — nothing declared, or only the initial keyword 'medium' (and
    /// descendants inheriting that). The generic 'monospace' carries its own size in a
    /// reference engine, and it substitutes only in this state; an authored
    /// 'font-size: 16px' blocks it even though it is numerically the default.
    /// Measured in Edge: parent 'font-size: medium' + child 'font-family: monospace'
    /// computes 13px, parent 'font-size: 16px' + the same child computes 16px.
    /// See <c>StyleAdjuster.AdjustMonospaceGenericFontSize</c>.</summary>
    public bool FontSizeIsDefault { get; set; } = true;
    public FontWeight FontWeight { get; set; } = FontWeight.Normal;
    /// <summary>'font-weight' as the page measured it (CSS Fonts 4 §4.2): a weight is any number
    /// from 1 to 1000 and the computed value says the number the page wrote — '550', '999' and
    /// '1.5' are each kept — while <see cref="FontWeight"/> is the enum step the face selection
    /// chooses. 'normal' and 'bold' write their numbers, and the two relative keywords are resolved
    /// against the parent's weight before either field is set (the whole table of §4.2 is measured
    /// in snapshots/out/_b294_ref_probeF.txt).</summary>
    public float FontWeightNumber { get; set; } = 400f;
    /// <summary>The weight this element inherited, kept apart from <see cref="FontWeightNumber">
    /// because 'bolder' and 'lighter' are read against the PARENT's weight (CSS Fonts 4 §4.2) and a
    /// second declaration on the same element must not resolve against the first one's answer —
    /// 'font: bolder 12px serif' applies its weight twice in this engine's pipeline, and resolving
    /// against the running value turned a 400 parent into 900 (measured: 700).</summary>
    public float? InheritedFontWeightNumber { get; set; }
    public FontStyleType FontStyle { get; set; } = FontStyleType.Normal;
    /// <summary>Authored angle of 'font-style: oblique &lt;angle&gt;' (CSS Fonts 4 §3.2.2).
    /// Null means the style asked for the font family's own oblique/italic face.</summary>
    public float? FontStyleObliqueDegrees { get; set; }

    /// <summary>The 'font-style' value as the reference engine serializes it: a bare
    /// 'oblique' is reported as 'italic' (only an authored angle survives as 'oblique &lt;angle&gt;'),
    /// measured for b225 §D. Kept in one place so getComputedStyle and any dump agree.</summary>
    public string FontStyleCssText => FontStyle switch
    {
        FontStyleType.Italic => "italic",
        FontStyleType.Oblique => FontStyleObliqueDegrees is { } deg
            ? $"oblique {deg.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}deg"
            : "italic",
        _ => "normal",
    };
    public float LineHeight { get; set; } = 1.5f;

    /// <summary>
    /// True while 'line-height' still has its initial value of 'normal', meaning
    /// the used value comes from the primary font's own line spacing rather than
    /// from <see cref="LineHeight"/>. Any code that assigns an explicit
    /// line-height must clear this flag, otherwise the assignment is ignored by
    /// line box construction.
    /// </summary>
    public bool LineHeightIsNormal { get; set; } = true;

    /// <summary>
    /// Used value of 'line-height' in pixels when it was specified as a length
    /// (for example '24px'). Null when line-height is 'normal' or a number /
    /// percentage, in which case <see cref="LineHeight"/> holds the multiplier.
    /// </summary>
    public float? LineHeightPx { get; set; }

    /// <summary>Whether <see cref="LineHeightPx"/> came from a math expression. The reference
    /// engine snaps only a calc()-derived line-height to its 1/64-pixel layout grid at the
    /// computed surface, never a plain length (measured: 'calc(1em + 5%)' on 11px reads
    /// '11.5469px' while '9.9px' and '120%' read back exactly as authored), so the serializer
    /// has to know which of the two produced the stored pixels.</summary>
    public bool LineHeightFromMath { get; set; }

    public SKColor Color { get; set; } = SKColors.Black;
    public SKColor? BackgroundColor { get; set; }
    public List<string>? BackgroundImage { get; set; }
    public Length? BackgroundPositionX { get; set; }
    public Length? BackgroundPositionY { get; set; }
    public BackgroundRepeat BackgroundRepeat { get; set; } = BackgroundRepeat.Repeat;

    // ── Per-layer background geometry (CSS Backgrounds 3 §2) ────────────────
    // A background is a LIST of layers and every geometry longhand takes its own
    // comma-separated list, which cycles against the image count INDEPENDENTLY:
    // "three images, two positions, one size" means position 3 wraps to position 1
    // while all three share the single size. Flattening the lists into the scalars
    // above lost whole layers (a two-layer background-size parsed to a degenerate
    // box and the element painted nothing), so the lists are kept as written and
    // indexed at paint time. The scalars still hold the FIRST layer: every consumer
    // that has not been converted reads those, and one-layer backgrounds — the
    // overwhelming majority — are bit-identical either way.

    public List<BackgroundPositionLayer>? BackgroundPositionLayers { get; set; }
    // The two axes of a position are longhands of their own (CSS Backgrounds 3 §4.1.1.1) and each
    // keeps its own list, because 'background-position-x: 10px, 20px' cycles against
    // 'background-position-y' independently of it. 'background-position' writes both.
    public List<Length?>? BackgroundPositionXLayers { get; set; }
    public List<Length?>? BackgroundPositionYLayers { get; set; }
    public List<BackgroundSizeLayer>? BackgroundSizeLayers { get; set; }
    public List<BackgroundRepeatPair>? BackgroundRepeatLayers { get; set; }
    public List<BackgroundAttachment>? BackgroundAttachmentLayers { get; set; }
    public List<string>? BackgroundOriginLayers { get; set; }
    public List<string>? BackgroundClipLayers { get; set; }
    public BackgroundAttachment BackgroundAttachment { get; set; } = BackgroundAttachment.Scroll;

    public TextAlignType TextAlign { get; set; } = TextAlignType.Start;
    /// <summary>The computed spelling of 'text-align' when it is not the word its alignment prints:
    /// the reference engine keeps a '-webkit-left', '-webkit-right' or '-webkit-center' the page
    /// authored as the computed value of that property, in that spelling, and passes it to the children
    /// that inherit it (measured: 'text-align: -webkit-center' answers 'getComputedStyle' with
    /// '-webkit-center', and a child of that element does too). Null prints the alignment's own word.</summary>
    public string? TextAlignLegacyKeyword { get; set; }

    /// <summary>The direction this style took from its parent, before any direction it set for itself.
    /// 'text-align: -webkit-match-parent' resolves a logical 'start'/'end' against this and not against
    /// <see cref="Direction"/>: an element that writes both 'direction: rtl' and 'match-parent' computes
    /// the side its parent reads, 'left' under an ltr parent (measured).</summary>
    public string ParentDirection { get; set; } = "ltr";

    /// <summary>Set the alignment and, with it, the spelling the computed surface prints. A rule that
    /// names an alignment itself — the UA sheet's 'center' for a heading — leaves no legacy keyword
    /// behind, so the pair is written here and nowhere else.</summary>
    public void SetTextAlign(TextAlignType value, string? legacyKeyword = null)
    {
        TextAlign = value;
        TextAlignLegacyKeyword = legacyKeyword;
    }
    public TextAlignLastType TextAlignLast { get; set; } = TextAlignLastType.Auto;
    public TextDecorationType TextDecoration { get; set; } = TextDecorationType.None;
    public VerticalAlignType VerticalAlign { get; set; } = VerticalAlignType.Baseline;
    /// <summary>'vertical-align' given as a length or percentage: the box's baseline
    /// is raised by this amount (positive) relative to the parent's (CSS 2.1 §10.8.1).
    /// A percentage resolves against the element's own computed line-height.</summary>
    public float? VerticalAlignOffsetPx { get; set; }
    /// <summary>True when a 'vertical-align' declaration was actually cascaded.
    /// Table cells default to 'middle', and that default must not override an
    /// explicit declaration (CSS 2.1 §17.5.2.6).
    /// </summary>
    public bool VerticalAlignIsAuthored { get; set; }
    public WhiteSpaceMode WhiteSpace { get; set; } = WhiteSpaceMode.Normal;
    /// <summary>'white-space' as the reference engine prints it (CSS Text 4 §1): the one word the two
    /// axes say together, and for the two pairs no single word holds, those two words in the order
    /// the longhands are named (measured: 'nowrap preserve-breaks' reads 'preserve-breaks nowrap',
    /// 'collapse wrap' reads 'normal'). Kept here so getComputedStyle, the cascade's own dump and the
    /// shorthand fold cannot print it three ways.</summary>
    public string WhiteSpaceCssText =>
        Acrux.Core.Css.ShorthandReparse.Fold(
            CssEnumFormatter.CssKeywordFromEnum(WhiteSpaceCollapse.ToString()),
            CssEnumFormatter.CssKeywordFromEnum(TextWrapMode.ToString()))
        ?? CssEnumFormatter.CssKeywordFromEnum(WhiteSpace.ToString());
    /// <summary>The modular pieces 'white-space' and 'text-wrap' are shorthands of
    /// (CSS Text 4 §1). <see cref="WhiteSpace"/> above stays the value layout consumes,
    /// and is always kept in sync with this triple by <c>CssPropertyApplier</c> —
    /// whichever of the shorthand and the longhands wins the cascade writes both.</summary>
    public WhiteSpaceCollapseType WhiteSpaceCollapse { get; set; } = WhiteSpaceCollapseType.Collapse;
    public TextWrapModeType TextWrapMode { get; set; } = TextWrapModeType.Wrap;
    /// <summary>'text-wrap-style'. <c>Auto</c> is the initial value; the legacy
    /// 'balance'/'pretty' keywords live on <see cref="TextWrap"/> so the existing
    /// line-balancing code keeps working.</summary>
    public TextWrapStyleType TextWrapStyle { get; set; } = TextWrapStyleType.Auto;
    public WordBreakMode WordBreak { get; set; } = WordBreakMode.Normal;
    public OverflowWrapMode OverflowWrap { get; set; } = OverflowWrapMode.Normal;

    // ---- Scrollbars (standard props + ::-webkit-scrollbar-* side-car) ----
    /// <summary>scrollbar-width: auto | thin | none.</summary>
    public ScrollbarWidthType ScrollbarWidth { get; set; } = ScrollbarWidthType.Auto;

    /// <summary>The space CSS Overflow 3 §3.5 reserves for a scrollbar that may not appear.</summary>
    public ScrollbarGutterType ScrollbarGutter { get; set; } = ScrollbarGutterType.Auto;

    // The keyword properties the reference engine declares and a page can read back, for which
    // this engine has no visual model yet (docs §4 #256). Each holds the canonical keyword text the
    // declaration settled to — the grammar has already run, so what is stored here is what the
    // reference engine prints — and null means nothing was declared, which is the initial value the
    // serializer answers from. They are strings rather than enums because the value they print is
    // the authored list in its canonical order, not a state the engine acts on.
    public string? TouchAction { get; set; }
    public string? PaintOrder { get; set; }
    public string? VectorEffect { get; set; }
    public string? ShapeRendering { get; set; }
    public string? ColorRendering { get; set; }
    public string? ColorInterpolation { get; set; }
    public string? ColorInterpolationFilters { get; set; }
    public string? ImageOrientation { get; set; }

    /// <summary>-webkit-text-security: the glyph each character of the element's text is replaced
    /// with. Null and 'none' both mean no masking; 'disc', 'circle' and 'square' name the three
    /// mask glyphs (CSS Text Security has the custom-character form, which the reference engine
    /// does not accept — measured, '-webkit-text-security: "X"' is no declaration at all).</summary>
    public string? TextSecurity { get; set; }
    /// <summary>scrollbar-color first value (thumb). Null = UA default.</summary>
    public SKColor? ScrollbarThumbColor { get; set; }
    /// <summary>scrollbar-color second value (track).</summary>
    public SKColor? ScrollbarTrackColor { get; set; }
    /// <summary>Collected ::-webkit-scrollbar-* part styles; null when none matched.</summary>
    public ScrollbarStyles? ScrollbarCustom { get; set; }

    public OverflowType Overflow { get; set; } = OverflowType.Visible;
    /// <summary>'overflow-clip-margin' (CSS Overflow 3 §4.1): how far the clip region
    /// may extend past the padding box. Only applies when the box actually clips, and
    /// a percentage resolves against the corresponding box's dimensions — the initial
    /// value is 0, so 'clip' hugs the padding box exactly.</summary>
    public Length? OverflowClipMargin { get; set; }
    /// <summary>The keyword form of 'overflow-clip-margin' (CSS Overflow 3 §4.1):
    /// the clip edge is pushed to the named box instead of by a length. The initial
    /// value is 0, which is 'padding-box' with no offset.</summary>
    public OverflowClipMarginBox OverflowClipMarginBox { get; set; } = OverflowClipMarginBox.PaddingBox;
    public OverflowType OverflowX { get; set; } = OverflowType.Visible;
    public OverflowType OverflowY { get; set; } = OverflowType.Visible;
    // CSS Scroll Snap 1 §6.1: the scroll-orientation margins are a four-sided box of lengths
    // whose initial is zero, and 'auto' is accepted as that zero. Nothing is stored for a side
    // the page never mentioned, so the computed value prints '0px' from the null.
    public Length? ScrollMarginTop { get; set; }
    public Length? ScrollMarginRight { get; set; }
    public Length? ScrollMarginBottom { get; set; }
    public Length? ScrollMarginLeft { get; set; }
    public Length? ScrollPaddingTop { get; set; }
    public Length? ScrollPaddingRight { get; set; }
    public Length? ScrollPaddingBottom { get; set; }
    public Length? ScrollPaddingLeft { get; set; }
    /// <summary>'caret-shape' (CSS UI 4 §4.3): 'auto' asks for the platform caret, 'bar' and
    /// 'block' ask for a specific shape. The engine draws one caret style, so the value is
    /// carried for the computed surface and for scripts, not for painting.</summary>
    /// <summary>'text-size-adjust' (CSS Mobile Text Size Adjustment 1 §2) as the page wrote it:
    /// 'auto', 'none' or a percentage. The property adjusts font sizes the platform would otherwise
    /// inflate, which this engine does not do, so the text is kept for the surfaces that read it —
    /// and the computed surface prints 'none' as the ratio it says (measured: 'none' computes
    /// '100%').</summary>
    public string TextSizeAdjust { get; set; } = "auto";
    /// <summary>'initial-letter' (CSS Line Grid 1 §4.1): 'normal' or the ascent with its optional
    /// descent, as written. No layout drops a large initial yet, so this is the read-back.</summary>
    public string InitialLetter { get; set; } = "normal";
    /// <summary>The word the page wrote for the line-break slot. The two names of it share one
    /// property (measured: '-webkit-line-break: strict' answers 'strict' from 'line-break' as well),
    /// but the legacy spelling has a word the modern set does not, and its computed value reads
    /// back that word ('after-white-space'), while 'line-break' beside it answers 'auto'.</summary>
    public string? LineBreakAuthored { get; set; }
    public string CaretShape { get; set; } = "auto";
    public VisibilityType Visibility { get; set; } = VisibilityType.Visible;
    public int? ZIndex { get; set; }
    /// <summary>Whether this box's <c>z-index</c> says anything about the painting order. CSS 2.1
    /// §E.2 gives one to a positioned box and CSS Flexbox 1 §4.3 / CSS Grid 1 §5.3 to a flex or grid
    /// item; a static in-flow box keeps the number as its <i>computed value</i> — measured, a plain
    /// div with 'z-index: 2' answers '2' — and paints with nothing. The cascade used to erase the
    /// number instead, which is what made the CSSOM read 'auto'.</summary>
    public bool ZIndexAffectsStacking { get; set; }
    public string? Cursor { get; set; } = "auto";
    public float Opacity { get; set; } = 1.0f;
    public List<BoxShadowValue>? BoxShadow { get; set; }
    public BackgroundSizeType BackgroundSize { get; set; } = BackgroundSizeType.Auto;
    public Length? BackgroundSizeWidth { get; set; }
    public Length? BackgroundSizeHeight { get; set; }

    public FlexDirectionType FlexDirection { get; set; } = FlexDirectionType.Row;
    public FlexWrapType FlexWrap { get; set; } = FlexWrapType.NoWrap;
    public float FlexGrow { get; set; } = 0;
    public float FlexShrink { get; set; } = 1;
    public Length FlexBasis { get; set; } = AutoLength.Instance;
    public JustifyContentType JustifyContent { get; set; } = JustifyContentType.FlexStart;
    public AlignItemsType AlignItems { get; set; } = AlignItemsType.Stretch;
    public AlignSelfType AlignSelf { get; set; } = AlignSelfType.Auto;

    public Length? MinWidth { get; set; }
    public Length? MaxWidth { get; set; }
    public Length? MinHeight { get; set; }
    public Length? MaxHeight { get; set; }

    public BoxSizingType BoxSizing { get; set; } = BoxSizingType.ContentBox;
    /// <summary>True when a 'box-sizing' declaration was actually cascaded. Table
    /// boxes default to border-box (their specified width is the border-box
    /// width), and that default must not override an explicit declaration.
    /// </summary>
    public bool BoxSizingIsAuthored { get; set; }
    public bool BorderCollapse { get; set; }
    public ListStyleType ListStyleType { get; set; } = ListStyleType.Disc;
    /// <summary>Marker text used when list-style-type is a &lt;string&gt;.</summary>
    public string? ListStyleTypeString { get; set; }
    /// <summary>The &lt;custom-ident&gt; of list-style-type when it names a @counter-style
    /// rule (CSS Counter Styles §3.2). Unknown names fall back to decimal.</summary>
    public string? ListStyleTypeName { get; set; }
    public string? ListStyleImage { get; set; }
    public ListStylePosition ListStylePosition { get; set; } = ListStylePosition.Outside;

    public string? Transform { get; set; }
    public string? TransformOrigin { get; set; } = "50% 50% 0";
    // Independent transform properties (CSS Transforms 2 §3.1-3.3). They apply in
    // the order translate → rotate → scale → transform.
    public string? Translate { get; set; }
    public string? Rotate { get; set; }
    public string? Scale { get; set; }
    /// <summary>'perspective' (CSS Transforms 1 §5) is a single non-negative length, kept in the
    /// canonical pixel spelling the cascade produced; 'none' is the initial value.</summary>
    public string? Perspective { get; set; }
    /// <summary>Both origins (CSS Transforms 1 §3/§5) are kept in the two- or three-token form the
    /// canonicaliser emits: keywords folded onto percentages, lengths in pixels.</summary>
    public string? PerspectiveOrigin { get; set; }
    public string? BackfaceVisibility { get; set; } = "visible";
    /// <summary>CSS Transforms 2 §5, initial 'flat'.</summary>
    public string? TransformStyle { get; set; } = "flat";
    /// <summary>CSS Transforms 1 §3, initial 'view-box' — the value the spec gives a
    /// non-SVG element, which is also the box its percentages resolve against.</summary>
    public string? TransformBox { get; set; } = "view-box";
    public string? Transition { get; set; }
    public string? TransitionDelay { get; set; }
    public string? TransitionDuration { get; set; }
    public string? TransitionProperty { get; set; }
    public string? TransitionTimingFunction { get; set; }
    public string? Animation { get; set; }
    public string? AnimationName { get; set; }
    public string? AnimationDuration { get; set; }
    public string? AnimationTimingFunction { get; set; }
    public string? AnimationDelay { get; set; }
    public string? AnimationIterationCount { get; set; }
    public string? AnimationDirection { get; set; }
    public string? AnimationFillMode { get; set; }
    public string? AnimationPlayState { get; set; }
    public string? PointerEvents { get; set; } = "auto";
    public string? UserSelect { get; set; } = "auto";
    /// <summary>Set when the authored 'display' keyword was 'flow-root'. Layout keeps
    /// seeing <see cref="DisplayType.Block"/> (that is exactly what flow-root is
    /// block-wise), so this only has to answer two questions: does the box establish a
    /// formatting context, and what does its computed value read back as
    /// (CSS Display 3 §3.3, measured: getComputedStyle().display === "flow-root").</summary>
    public bool DisplayIsFlowRoot { get; set; }

    /// <summary>The computed 'display' text for the pair of keywords the layout enum has no member
    /// for — 'inline-table' and 'block ruby' are laid out as a table and as a ruby box, but the
    /// reference engine answers both words (CSS Display 3 §3.2, measured). Null for every value the
    /// enum already spells, so the printer below keeps its own answer for them.</summary>
    public string? DisplayText { get; set; }

    /// <summary>The computed 'display' text, including the flow-root keyword that the
    /// layout-facing <see cref="DisplayType"/> cannot express.</summary>
    public string DisplayCssText => DisplayText ?? (DisplayIsFlowRoot
        // The multi-keyword form keeps its 'list-item' addition after the internal keyword
        // (measured: 'display:flow-root list-item' reads back exactly that way).
        ? (Display == DisplayType.ListItem ? "flow-root list-item" : "flow-root")
        : Display.ToCssString());

    /// <summary>'line-height' as a computed style reports it: 'normal', or a length. A
    /// multiplier or percentage is resolved against this element's own font size, which is
    /// what the reference engine answers for '1.5', '150%' and '2em' alike.</summary>
    public string LineHeightCssText
    {
        get
        {
            if (LineHeightIsNormal) return "normal";
            var px = LineHeightPx ?? LineHeight * (FontSize > 0 ? FontSize : 16f);
            // A calc()-derived line-height sits on the reference engine's 1/64-pixel grid; a plain
            // length or multiplier does not (measured, and see the 'line-height' serializer case).
            if (LineHeightPx is float mathPx && LineHeightFromMath)
                px = (float)(System.Math.Floor(mathPx * 64) / 64);
            return Acrux.Core.Dom.Animations.CssValueTokenizer.Num(px) + "px";
        }
    }

    public string Direction { get; set; } = "ltr";

    /// <summary>Whether this style's inline axis runs right-to-left. Vertical writing modes
    /// also flip the inline axis, but they resolve through <c>Space.Direction</c> in layout;
    /// this is the horizontal-tb case that CSS Logical Properties 1 §8 defines.</summary>
    public bool IsInlineRightToLeft =>
        string.Equals(Direction, "rtl", StringComparison.OrdinalIgnoreCase);

    /// <summary>The used float side. Layout must read this, never <c>Float</c> directly,
    /// whenever it has to know which physical edge a float hugs.</summary>
    public FloatType PhysicalFloat => CssFloatKeywords.ToPhysical(Float, IsInlineRightToLeft);

    /// <summary>The used clear side; see <see cref="PhysicalFloat"/>.</summary>
    public ClearType PhysicalClear => CssFloatKeywords.ToPhysical(Clear, IsInlineRightToLeft);
    /// <summary>Logical box properties as authored, queued for a second mapping pass
    /// in <c>StyleAdjuster</c>. A logical edge addresses an edge, not a side, so it
    /// resolves against the element's <i>final</i> computed 'direction' (CSS Logical
    /// Properties 1 §2): <c>{ margin-inline-start: 13px; direction: rtl }</c> still
    /// lands on the right, which a single pass over the declarations cannot know.
    /// Null until a logical box property is seen.</summary>
    public System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>>? PendingBoxEdgeProperties { get; set; }
    public float LetterSpacing { get; set; }
    public float WordSpacing { get; set; }
    /// <summary>'letter-spacing' / 'word-spacing' are 'normal' until a length is declared for
    /// them (CSS Text 4 §5.1). The effect of 'normal' and of '0px' on the glyphs is the same,
    /// but they are different computed values, and the CSSOM has to tell them apart.</summary>
    public bool LetterSpacingIsNormal { get; set; } = true;
    public bool WordSpacingIsNormal { get; set; } = true;
    /// <summary>An authored percentage on the two spacing properties. A percentage is priced only at
    /// used-value time, so the computed value keeps it as the page wrote it (measured:
    /// 'letter-spacing: 50%' computes '50%', and a child inherits that same '50%') while the fields
    /// above still carry the font-relative pixels the line layouter uses. Zero means none was
    /// authored. The two properties differ on nothing else — but 'letter-spacing' also calls a zero
    /// length 'normal' on the computed surface (measured: '0' and '0em' both read 'normal'), which
    /// 'word-spacing' does not ('0' reads '0px').</summary>
    public float LetterSpacingPercent { get; set; }
    public float WordSpacingPercent { get; set; }
    public float TextIndent { get; set; }
    /// <summary>'text-indent: hanging' inverts the indent: the first line stays at
    /// the start edge and the remaining lines are indented (CSS Text 3 §5.2).</summary>
    public bool TextIndentHanging { get; set; }
    /// <summary>'text-indent: each-line' also indents the lines that follow a forced
    /// break, not just the first line of the block (CSS Text 3 §5.2).</summary>
    public bool TextIndentEachLine { get; set; }
    /// <summary>Percentage part of 'text-indent', resolved against the containing
    /// block's inline size at line-break time (CSS Text 3 §5.2).</summary>
    public float TextIndentPercent { get; set; }
    /// <summary>A calc()/min()/max()/clamp() text-indent whose percentage must
    /// resolve against the containing block inline size, deferred to line-break
    /// time. Stores the raw math expression; null when text-indent is not math.</summary>
    public string? TextIndentMath { get; set; }
    public string TextTransform { get; set; } = "none";
    public TextOverflowType TextOverflow { get; set; } = TextOverflowType.Clip;
    /// <summary>The &lt;string&gt; form of 'text-overflow' (CSS UI 4 §4.4). When set it
    /// replaces the ellipsis glyph, and the truncation reserves the string's own
    /// measured width instead.</summary>
    public string? TextOverflowString { get; set; }
    // -webkit-line-clamp / line-clamp: max number of visible lines before the
    // block truncates with an ellipsis. 0 means no clamping.
    public int LineClamp { get; set; }
    // text-wrap keyword: "normal" | "balance" | "nowrap" | "pretty" (lowercased).
    public string TextWrap { get; set; } = "normal";
    public List<TextShadowValue> TextShadow { get; set; } = new();
public TextDecorationLineType TextDecorationLine { get; set; } = TextDecorationLineType.None;
public TextDecorationStyleType TextDecorationStyle { get; set; } = TextDecorationStyleType.Solid;
/// <summary>'text-decoration-color' as authored. Meaningful only when
/// <see cref="TextDecorationColorIsAuto"/> is false; the initial value 'auto'
/// paints with the element's own 'color', which is resolved at use time.</summary>
public SKColor TextDecorationColor { get; set; }
/// <summary>Authored 'auto' keyword (or no declaration at all) for
/// 'text-decoration-color' (CSS Text Decoration 4 §3.2, initial value 'auto').
/// The alpha channel cannot double as this marker: an explicit 'transparent'
/// must stay invisible, while 'auto' must resolve to 'color'.</summary>
public bool TextDecorationColorIsAuto { get; set; } = true;
/// <summary><see cref="TextDecorationColor"/> with 'auto' resolved to the
/// element's own 'color', as a reference engine's computed value reports it.</summary>
public SKColor ResolvedTextDecorationColor => TextDecorationColorIsAuto ? Color : TextDecorationColor;
/// <summary>Resolved 'text-decoration-thickness' in px; NaN means 'auto'.</summary>
public float TextDecorationThickness { get; set; } = float.NaN;
/// <summary>'text-decoration-thickness: from-font' (CSS Text Decoration 4 §3.4).</summary>
public bool TextDecorationThicknessFromFont { get; set; }
/// <summary>An authored percentage of 'text-decoration-thickness', in percent (10 for '10%').
/// The reference engine resolves a percentage only at used-value time, so the computed value
/// keeps it (measured: '10%' reads back '10%'); <see cref="TextDecorationThickness"/> still
/// carries the font-relative pixels the painter uses. Zero means none was authored.</summary>
public float TextDecorationThicknessPercent { get; set; }
/// <summary>Authored 'auto' keyword of 'text-underline-offset'.</summary>
public bool TextUnderlineOffsetIsAuto { get; set; } = true;
public float TextUnderlineOffset { get; set; }
/// <summary>An authored percentage of 'text-underline-offset', kept on the computed surface the way
/// the thickness percentage is (measured: 'text-underline-offset: 50%' computes '50%').</summary>
public float TextUnderlineOffsetPercent { get; set; }
/// <summary>'baseline-source' (CSS Inline 3 §3.1): the three keywords of the set, 'auto' the initial
/// (measured — 'none' is not one of them, and a box that declares nothing answers 'auto').</summary>
public string BaselineSource { get; set; } = "auto";
/// <summary>'text-underline-position' (CSS Text Decoration 4 §3.2).</summary>
public TextUnderlinePositionType TextUnderlinePosition { get; set; } = TextUnderlinePositionType.Auto;
/// <summary>'text-decoration-skip-ink' (CSS Text Decoration 4 §2.1).</summary>
public TextDecorationSkipInkType TextDecorationSkipInk { get; set; } = TextDecorationSkipInkType.Auto;
/// <summary>'box-decoration-break' (CSS Fragmentation 3 §4.2): whether a box that
/// is split across lines/columns repeats its decoration on each fragment.</summary>
public BoxDecorationBreakType BoxDecorationBreak { get; set; } = BoxDecorationBreakType.Slice;

private System.Collections.Generic.List<AppliedTextDecoration>? _appliedTextDecorations;

/// <summary>
/// The list of text decorations that apply to text in this style, gathering
/// this style's own text-decoration properties. Mirrors
/// ComputedStyle::AppliedTextDecorations() in applied_text_decoration.h. The
/// instance is cached so that reference identity can be compared (the paint
/// pipeline uses identity to detect decoration propagation across a parent
/// chain, see inline_paint_context.cc).
/// </summary>
    public System.Collections.Generic.List<AppliedTextDecoration> AppliedTextDecorations()
    {
        if (_appliedTextDecorations != null)
            return _appliedTextDecorations;

        var list = new System.Collections.Generic.List<AppliedTextDecoration>();
        if (TextDecorationLine != TextDecorationLineType.None)
        {
            // 'text-decoration-color' has the initial value 'auto', which paints
            // with the originating box's own text color. That fallback must key on
            // the 'auto' keyword itself, not on the alpha channel — an authored
            // 'transparent' is an explicit color and draws nothing.
            var decorationColor = ResolvedTextDecorationColor;
            list.Add(new AppliedTextDecoration(
                TextDecorationLine, TextDecorationStyle, decorationColor,
                TextDecorationThickness, TextDecorationThicknessFromFont,
                TextUnderlineOffset, TextUnderlineOffsetIsAuto, TextUnderlinePosition,
                TextDecorationSkipInk != TextDecorationSkipInkType.None, FontSize));
        }
        _appliedTextDecorations = list;
        return list;
    }

    /// <summary>The text decorations before applying ::first-line overrides.</summary>
    public System.Collections.Generic.List<AppliedTextDecoration> BaseAppliedTextDecorations() => AppliedTextDecorations();
    public string TextEmphasis { get; set; } = "none";
    /// <summary>The values of the properties this engine reads, validates, inherits and echoes and
    /// does not yet consume — scroll snapping, container queries, the SVG keyword family, the rest
    /// of <c>font-variant</c>. One map, driven by the table in
    /// <see cref="Acrux.Core.Css.Resolver.EchoedProperties"/>, so the cascade, inheritance and
    /// <c>getComputedStyle</c> cannot disagree about a property none of them acts on. A property
    /// leaves this map when it gains a real field with a consumer.</summary>
    public Dictionary<string, string>? Echoed { get; set; }

    public string? GetEchoed(string name)
        => Echoed != null && Echoed.TryGetValue(name, out var value) ? value : null;

    public void SetEchoed(string name, string value)
        => (Echoed ??= new Dictionary<string, string>(StringComparer.Ordinal))[name] = value;

    public string TextEmphasisColor { get; set; } = "currentcolor";
    public string TextEmphasisStyle { get; set; } = "none";
    /// <summary>CSS Text Emphasis 1 §3.3. The vertical side is the one that always prints; a
/// horizontal side is remembered only because the page may have written it, and the computed
/// surface answers it for a 'left' and never for a 'right' (measured: 'over right' computes 'over',
/// 'over left' computes 'over left'), which is why the initial value says one word and not two.</summary>
    public string TextEmphasisPosition { get; set; } = "over";

    public Length RowGap { get; set; } = new PixelLength(0);
    public Length ColumnGap { get; set; } = new PixelLength(0);
    /// <summary>'row-gap'/'column-gap' are 'normal' until a length or percentage is authored
    /// (CSS Box Alignment 3 §3.1, measured: a box that never mentions a gap reports 'normal',
    /// and 'gap: 0px' reports '0px'). The layout uses zero for 'normal', so the lengths above
    /// stay as they are and only the spelling is tracked here.</summary>
    public bool RowGapIsNormal { get; set; } = true;
    public bool ColumnGapIsNormal { get; set; } = true;
    public int ColumnCount { get; set; }
    public Length? ColumnWidth { get; set; }
    // 'column-fill: balance | auto'. Balance (the initial value) equalises column
    // heights; auto fills each column to the fragmentainer height before the next.
    public string ColumnFill { get; set; } = "balance";

    // A5: column-rule (multicol separator line). Default 'medium none currentcolor'.
    public float ColumnRuleWidth { get; set; } = 3f;
    public BorderStyle ColumnRuleStyle { get; set; } = BorderStyle.None;
    public SKColor? ColumnRuleColor { get; set; }

    public float OutlineWidth { get; set; }
    public SKColor OutlineColor { get; set; } = SKColors.Black;
    public BorderStyle OutlineStyle { get; set; } = BorderStyle.None;
    /// <summary>'outline-style: auto' (CSS UI 4 §3.3) — a style of its own that only the outline
    /// takes, so it lives beside the shared <see cref="OutlineStyle"/> rather than in the border
    /// enum. The reference engine keeps the word in its computed value (measured).</summary>
    public bool OutlineStyleIsAuto { get; set; }
    public float OutlineOffset { get; set; }
    public string TableLayout { get; set; } = "auto";
    public string CaptionSide { get; set; } = "top";
    public string EmptyCells { get; set; } = "show";
    public string? Content { get; set; }
    public string CounterIncrement { get; set; } = "none";
    public string CounterReset { get; set; } = "none";
    public string CounterSet { get; set; } = "none";
    public string Quotes { get; set; } = "auto";

    public int Order { get; set; }

    /// <summary>Bit set of color properties whose declared value was the keyword
    /// `currentcolor`. The used value can only be known after inheritance, so the
    /// cascade records the slots here and StyleAdjuster resolves them against the
    /// computed `color` (CSS Color 3 §4.4).
    /// The border and outline colours start out as currentcolor because that is their
    /// initial value (CSS Backgrounds 3 §4, CSS UI 4 §5), so an undeclared border paints
    /// the element's text colour; an explicit value clears the bit as it is applied.</summary>
    public uint CurrentColorSlots { get; set; } =
        (uint)(ComputedStyle.CurrentColorSlot.AllBorders | ComputedStyle.CurrentColorSlot.Outline);

    [Flags]
    public enum CurrentColorSlot : uint
    {
        None = 0,
        BorderTop = 1 << 0,
        BorderRight = 1 << 1,
        BorderBottom = 1 << 2,
        BorderLeft = 1 << 3,
        Outline = 1 << 4,
        TextDecoration = 1 << 5,
        ColumnRule = 1 << 6,
        Caret = 1 << 7,
        /// <summary>The two halves of 'scrollbar-color' (CSS Scrollbars 1 §3.1). A page may write
        /// 'currentcolor' for either, and like the borders it means this element's own colour, which
        /// is only known after inheritance — recorded here so StyleAdjuster resolves it there
        /// (measured: 'scrollbar-color: currentcolor blue' on a box whose colour is rgb(9,9,9)
        /// computes 'rgb(9, 9, 9) rgb(0, 0, 255)', not black.</summary>
        ScrollbarThumb = 1 << 8,
        ScrollbarTrack = 1 << 9,
        /// <summary>'background-color' (CSS Backgrounds 3 §4.1). Its initial is transparent, so a
        /// page that writes 'currentcolor' is the only way the text colour gets in — and the colour
        /// is not known until inheritance is done (measured: a box whose own colour is rgb(9,9,9)
        /// computes 'background-color: rgb(9, 9, 9)' for that declaration).</summary>
        Background = 1 << 10,
        /// <summary>'accent-color' (CSS UI 4 §3.8). Its initial is the keyword 'auto', so the text
        /// colour only arrives through a declaration that names 'currentcolor' (measured: a box
        /// whose colour is rgb(9,9,9) computes that, not 'auto' and not black).</summary>
        Accent = 1 << 11,
        /// <summary>'color' itself (CSS Color 3 §4.4). On the text colour the keyword names the
        /// value the element <i>inherits</i>, not the one it settles on, so it can only be read
        /// from the parent's style — the reference engine answers a child's 'color: currentcolor'
        /// with its parent's colour, and the initial black only on a root with nothing above it.</summary>
        OwnColor = 1 << 12,
        AllBorders = BorderTop | BorderRight | BorderBottom | BorderLeft,
    }
    public float AspectRatio { get; set; }

    /// <summary>'aspect-ratio' in the form it prints in: the pair the author wrote, or the
    /// single number with 1 as its denominator (CSS Box Sizing 4 §6; measured, '1/2' reads back
    /// as '1 / 2' and '0.5' as '0.5 / 1', because the property's value is a ratio of two
    /// numbers rather than a quotient). Null when the property is 'auto'.</summary>
    public string? AspectRatioPair { get; set; }
    public ObjectFitType ObjectFit { get; set; } = ObjectFitType.Fill;
    public Length? ObjectPositionX { get; set; }
    public Length? ObjectPositionY { get; set; }
    public string FlexFlow { get; set; } = "row nowrap";
    /// <summary>CSS Box Alignment 3 §3: 'normal' is the initial value of the content-distribution
    /// properties, and it behaves as 'stretch' in a flex container and as 'start' in a block
    /// flow. The layout consumers map every keyword they do not know onto that same fallback,
    /// so the field carries the authored keyword and the initial is spelled as the standard
    /// spells it (measured: a plain box reports <c>align-content: normal</c>).</summary>
    public string AlignContent { get; set; } = "normal";
    public string JustifyItems { get; set; } = "normal";
    public string JustifySelf { get; set; } = "auto";
    /// <summary>The authored spelling of 'align-items' and 'justify-content'. The engine's own
    /// alignment enums fold the CSS 2.1 keywords ('start', 'end', 'left', 'right') onto the
    /// legacy flex ones, which is enough to lay the box out but is not what the property reads
    /// back: a reference engine keeps the keyword the page wrote (measured:
    /// <c>align-items: end</c> computes to 'end', not to 'flex-end', and the initial value is
    /// the keyword 'normal', which no enum member expresses). Empty means the property was never
    /// authored, so the computed value is 'normal'.</summary>
    public string AlignItemsCssText { get; set; } = "";
    public string JustifyContentCssText { get; set; } = "";
    /// <summary>The authored spelling of 'align-self', for the same reason as the two above: its
    /// initial 'auto' inherits the parent's 'align-items', so the enum alone could not tell an
    /// authored 'end' from the 'flex-end' it lays out as (measured: 'end' reads back as 'end').</summary>
    public string AlignSelfCssText { get; set; } = "";
    public string PlaceContent { get; set; } = "normal";
    public string PlaceItems { get; set; } = "normal";
    public string PlaceSelf { get; set; } = "auto";

    public string? GridTemplateColumns { get; set; }
    public string? GridTemplateRows { get; set; }
    public string? GridTemplateAreas { get; set; }
    /// <summary>The track sizes the grid algorithm settled on, written by layout and read back by
    /// the CSSOM: a reference engine answers <see cref="grid-template-columns"/> with the USED
    /// track list, not the authored one (measured: 'grid-template-columns: 1fr 2fr' in a 100px
    /// grid reads back '33.3281px 66.6719px'). They are a layout result, so unlike every other
    /// field here they are not inherited and not cloned.</summary>
    public float[]? GridUsedColumnSizes { get; set; }
    public float[]? GridUsedRowSizes { get; set; }
    public string? GridAutoColumns { get; set; } = "auto";
    public string? GridAutoRows { get; set; } = "auto";
    public GridAutoFlowType GridAutoFlow { get; set; } = GridAutoFlowType.Row;
    public string? GridColumnStart { get; set; }
    public string? GridColumnEnd { get; set; }
    public string? GridRowStart { get; set; }
    public string? GridRowEnd { get; set; }
    public string? GridColumn { get; set; }
    public string? GridRow { get; set; }
    public string? GridArea { get; set; }
    public string? Grid { get; set; }

    public string BackgroundClip { get; set; } = "border-box";
    public string BackgroundOrigin { get; set; } = "padding-box";
    public BackgroundBlendModeType BackgroundBlendMode { get; set; } = BackgroundBlendModeType.Normal;

    public WritingModeType WritingMode { get; set; } = WritingModeType.HorizontalTb;
    // CSS Text 3 §4.4: the initial value is 'manual', which still honours the soft
    // hyphens the author wrote — only 'none' removes those break opportunities.
    public HyphensType Hyphens { get; set; } = HyphensType.Manual;
    /// <summary>'hyphenate-character' (CSS Text 4 §5.1, inherited). 'auto' lets the
    /// engine pick the language's hyphen, which in practice is '-'; any other value is
    /// the literal string drawn at a break — including a multi-character one, and the
    /// empty string, which breaks without drawing anything. Measured in Edge: 'auto',
    /// '-' and an invalid 'none' all give a 6.67px mark at 20px, '"="' gives 11.69,
    /// '"→"' gives 20.00 and '">>"' gives 23.36. Note 'none' is NOT a value of this
    /// property, so it must be dropped rather than parsed.</summary>
    public string HyphenateCharacter { get; set; } = "auto";
    /// <summary>The text actually drawn at a soft-hyphen break.</summary>
    public string EffectiveHyphenText => HyphenateCharacter == "auto" ? "-" : HyphenateCharacter;
    /// <summary>CSS Multi-Column 1 §3: 'column-span: all' makes the box span every
    /// column of its multicol ancestor.</summary>
    public bool ColumnSpanAll { get; set; }
    public float TabSize { get; set; } = 8;
    /// <summary>'tab-size' given in absolute/relative length units (CSS Text 3 §3.4).
    /// When set it wins over the unitless <see cref="TabSize"/> space count.</summary>
    public float? TabSizePx { get; set; }
    public ScrollBehaviorType ScrollBehavior { get; set; } = ScrollBehaviorType.Auto;
    public OverscrollBehaviorType OverscrollBehavior { get; set; } = OverscrollBehaviorType.Auto;
    public OverscrollBehaviorType OverscrollBehaviorX { get; set; } = OverscrollBehaviorType.Auto;
    public OverscrollBehaviorType OverscrollBehaviorY { get; set; } = OverscrollBehaviorType.Auto;
    public OverflowAnchorType OverflowAnchor { get; set; } = OverflowAnchorType.Auto;
    public ContainType Contain { get; set; } = ContainType.None;
    public ContentVisibilityType ContentVisibility { get; set; } = ContentVisibilityType.Visible;

    /// <summary>CSS Containment 3 §2.2/§2.3: 'layout' and 'paint' each establish an
    /// independent formatting context, while 'size' and 'style' do not — measured on the
    /// reference engine, a 'contain: style' box still lets its child's block-start margin
    /// collapse through it (20px where 'contain: layout' reports 40px).</summary>
    public bool HasLayoutContainment => (Contain & (ContainType.Layout | ContainType.Paint)) != 0;
    public bool HasPaintContainment => (Contain & ContainType.Paint) != 0;

    /// <summary>Style containment: the keyword, or either non-visible
    /// 'content-visibility' value, which implies it (CSS Containment 3 §3).</summary>
    public bool HasStyleContainment => (Contain & ContainType.Style) != 0
        || ContentVisibility is not ContentVisibilityType.Visible;

    /// <summary>CSS Containment 3 §3: 'content-visibility: hidden' applies size containment
    /// while its contents are not rendered, so the box collapses to its contain-intrinsic
    /// fallback; 'auto' only does so while it is skipped, which this engine never does (it
    /// renders the whole document), so 'auto' keeps its content block size.</summary>
    public bool HasSizeContainment => (Contain & ContainType.Size) != 0
        || ContentVisibility == ContentVisibilityType.Hidden;

    /// <summary>CSS Containment 3 §2.3: the 'inline-size' keyword contains the INLINE axis
    /// only, so the block size still comes from the contents. Measured on the reference
    /// engine, an inline-block with 'contain: inline-size' around a 100px child is 110px
    /// tall and 0px wide, while the same box with 'contain: size' is 0x0; 'inline-size'
    /// furthermore does not imply layout containment there (an absolutely positioned
    /// descendant still resolves against the initial containing block).</summary>
    public bool HasInlineAxisSizeContainment => (Contain & (ContainType.Size | ContainType.InlineSize)) != 0
        || ContentVisibility == ContentVisibilityType.Hidden;

    /// <summary>The union of the containment flags that turn the box into a paint boundary:
    /// layout and paint containment, and either non-visible 'content-visibility' value.</summary>
    public bool CreatesContainmentContext =>
        HasLayoutContainment || ContentVisibility is ContentVisibilityType.Auto or ContentVisibilityType.Hidden;

    /// <summary>'contain-intrinsic-width' / '-height': the size that replaces the box's own
    /// intrinsic size while size containment is on. Null means 'none' — no replacement, so
    /// the contained axis measures 0. The auto bit is the remembered-size variant of
    /// 'contain-intrinsic-size: auto &lt;length&gt;'; with no skip rendering it behaves as the
    /// fallback length, but it is kept so the computed value round-trips.</summary>
    public Length? ContainIntrinsicWidth { get; set; }
    public Length? ContainIntrinsicHeight { get; set; }
    public bool ContainIntrinsicWidthIsAuto { get; set; }
    public bool ContainIntrinsicHeightIsAuto { get; set; }

    public string WillChange { get; set; } = "auto";
    public SKColor? AccentColor { get; set; }
    public SKColor? CaretColor { get; set; }
    public string ColorScheme { get; set; } = "normal";

    /// <summary>The scheme this box paints under, which is not the same fact as the one it declares.
    /// 'color-scheme' is not inherited (CSS Color Adjustment 1 §5.2, measured: a div under a root that
    /// says 'dark' still answers 'normal' for itself), yet 'light-dark()' inside that div still picks
    /// the dark branch — the reference engine propagates the *used* scheme down the tree while the
    /// declared one stays where it was written. This field carries the used scheme; the cascade writes
    /// both from a declaration, inheritance copies only this one.</summary>
    public string EffectiveColorScheme { get; set; } = "normal";

    /// <summary>CSS UI 4 §4.3 'appearance'. The initial value is 'none' — only a box the
    /// user-agent stylesheet puts a widget on reports 'auto', so a plain element answers
    /// 'none' even though the engine has no widget to remove. The reference engine folds
    /// <c>-webkit-appearance</c> into this one property: writing
    /// <c>-webkit-appearance: checkbox</c> changes the computed <c>appearance</c> to
    /// 'checkbox'. What a control PAINTS as is not in this value at all — a text field, a
    /// tick box and a menu list all compute 'auto' — it is carried beside it in
    /// <see cref="NativeThemeFamily"/>.</summary>
    public string Appearance { get; set; } = "none";

    /// <summary>Which native widget a box with <c>appearance: auto</c> draws. This is not a CSS
    /// property: the reference engine derives it from the element (a checkbox input, a button, a
    /// text field), which is why the 'appearance' a page reads back stays 'auto'. Null means the
    /// box has no widget of its own.</summary>
    public string? NativeThemeFamily { get; set; }

    /// <summary>The appearance to paint with: an author-named compat keyword wins, otherwise
    /// <c>auto</c> falls back to the element's own widget, and <c>none</c> paints no widget.</summary>
    public string PaintAppearance
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Appearance) || Appearance == "auto")
                return NativeThemeFamily ?? "auto";
            return Appearance;
        }
    }

    /// <summary>CSS 'field-sizing' (shipped by the reference engine as
    /// <c>normal | content</c>): 'content' replaces a text control's rendered size with the
    /// size of its own content — the value text, or the placeholder when there is none. The
    /// initial 'normal' keeps the widget size, which is what the reference engine reports as
    /// the computed value <c>fixed</c> on a form control.</summary>
    public FieldSizingType FieldSizing { get; set; } = FieldSizingType.Fixed;
    /// <summary>'math-style' and 'math-shift' (CSS MathML Core §5.3): both inherited, one with two
    /// words and one with the single word the engines measured here answer. 'superscript' and
    /// 'subscript' are the spec's 'math-shift' and this engine keeps the field for them without
    /// claiming the values (measured: both are dropped by the reference engine).</summary>
    public string MathStyle { get; set; } = "normal";
    public string MathShift { get; set; } = "normal";
    /// <summary>'clip' (CSS 2.1 §11.1.2) as the engine prints it: 'auto', or the rect() with its
    /// four comma-separated sides. The modern clipping is 'clip-path'; this is the legacy property
    /// an absolutely positioned box still answers, and the reference engine reports the text back
    /// exactly as its own canonicaliser writes it (measured: 'rect(0px, 1px, 2px, 3px)').</summary>
    public string Clip { get; set; } = "auto";

    public ForcedColorAdjustType ForcedColorAdjust { get; set; } = ForcedColorAdjustType.Auto;
    public ImageRenderingType ImageRendering { get; set; } = ImageRenderingType.Auto;
    public IsolationType Isolation { get; set; } = IsolationType.Auto;
    public MixBlendModeType MixBlendMode { get; set; } = MixBlendModeType.Normal;
    public string? Filter { get; set; }
    public string? BackdropFilter { get; set; }
    public string? ClipPath { get; set; }
    public string? Mask { get; set; }
    public string? MaskImage { get; set; }
    public string? MaskClip { get; set; }
    public string? MaskComposite { get; set; }
    public string? MaskMode { get; set; }
    public string? MaskOrigin { get; set; }
    public string? MaskPosition { get; set; }
    public string? MaskRepeat { get; set; }
    public string? MaskSize { get; set; }

    /// <summary>Per-layer values of the mask geometry longhands, the same shape the background
    /// longhands use: the scalar above holds the FIRST layer (so every single-layer mask keeps
    /// its existing path), and the list carries the rest. A mask with three images and two
    /// positions cycles the positions independently — CSS Backgrounds 3 §2, which 'mask'
    /// inherits verbatim (measured: 'mask-size: 50% 50%, 20px' on three layers computes back as
    /// '50% 50%, 20px, 50% 50%').</summary>
    public List<string>? MaskPositionLayers { get; set; }
    public List<string>? MaskSizeLayers { get; set; }
    public List<string>? MaskRepeatLayers { get; set; }
    public List<string>? MaskClipLayers { get; set; }
    public List<string>? MaskOriginLayers { get; set; }
    public List<string>? MaskModeLayers { get; set; }
    public List<string>? MaskCompositeLayers { get; set; }
    public LineBreakType LineBreak { get; set; } = LineBreakType.Auto;
    public TextJustifyType TextJustify { get; set; } = TextJustifyType.Auto;
    public ResizeType Resize { get; set; } = ResizeType.None;
    public string? HangingPunctuation { get; set; } = "none";
    public string? RubyAlign { get; set; } = "space-around";
    public string RubyPosition { get; set; } = "over";
    public float BorderSpacing { get; set; }
    /// <summary>Row (block-axis) border-spacing. 'border-spacing' takes one or two
    /// lengths; the second one only applies between rows (CSS 2.1 §17.5). Unset means
    /// "same as the column spacing", which is what a single value declares.</summary>
    public float? BorderRowSpacing { get; set; }
    public float UsedBorderRowSpacing => BorderRowSpacing ?? BorderSpacing;
    public string? BorderImageSource { get; set; }

    /// <summary>The source as a page reads it back — the <c>url(…)</c> or image function the
    /// declaration carried — kept apart from <see cref="BorderImageSource"/>, which is the path
    /// the nine-piece painter opens. Null means the property is at its initial 'none'.</summary>
    public string? BorderImageSourceText { get; set; }
    public string BorderImageSlice { get; set; } = "100%";
    public string BorderImageWidth { get; set; } = "1";
    public string BorderImageRepeat { get; set; } = "stretch";
    public string BorderImageOutset { get; set; } = "0";
    public float Zoom { get; set; } = 1;
    public int Orphans { get; set; } = 2;
    public int Widows { get; set; } = 2;
    /// <summary>'break-before' / 'break-after' and their legacy 'page-break-*' spellings share one
    /// slot per axis, holding the modern CSS Fragmentation 3 keyword ('auto' when nothing was
    /// authored; null is that 'auto'). Non-inherited (measured). The legacy name re-spells 'page' as
    /// 'always' and reads the empty string for a value it has no word for.</summary>
    public string? BreakBefore { get; set; }
    public string? BreakAfter { get; set; }
    public string? BreakInside { get; set; }
    public string FontVariant { get; set; } = "normal";
    public string FontVariantCaps { get; set; } = "normal";
    public string FontKerning { get; set; } = "auto";
    public string FontStretch { get; set; } = "normal";
    public FontSynthesisType FontSynthesis { get; set; } = FontSynthesisType.Auto;
    public string FontOpticalSizing { get; set; } = "auto";
    public string FontVariationSettings { get; set; } = "normal";
    public string FontFeatureSettings { get; set; } = "normal";
    /// <summary>'font-size-adjust' (CSS Fonts 3 §7.4). Null is the keyword 'none' — the initial
    /// value — and a ratio of zero is a number the page asked for, so the two cannot share a
    /// sentinel. 'from-font' is the third spelling the reference engine answers with the font's own
    /// aspect value; this engine has no aspect table to read, so it stays 'none' (gap #278).</summary>
    public float? FontSizeAdjust { get; set; }
    /// <summary>CSS Fonts 4 §8.6: the metric the ratio beside it is measured from. 'ex-height' is
    /// the metric a bare number means, so it keeps no word of its own here and the print does not
    /// write it (measured: 'ex-height 0.5' echoes and computes '0.5'); the other three the reference
    /// engine takes — 'cap-height', 'ch-width' and 'ic-height' — are written back before the number
    /// on both surfaces (measured, all three, and 'bu-scale' is refused).</summary>
    public string? FontSizeAdjustTag { get; set; }
    public string TextRendering { get; set; } = "auto";
    public string UnicodeBidi { get; set; } = "normal";

    public float GetWidth(float viewportWidth, float rootFontSize)
    {
        if (Width is AutoLength) return float.NaN;
        return Width.ToPixels(viewportWidth, rootFontSize, viewportWidth, 0);
    }

    public float GetHeight(float viewportHeight, float rootFontSize)
    {
        if (Height is AutoLength) return float.NaN;
        return Height.ToPixels(viewportHeight, rootFontSize, 0, viewportHeight);
    }

    /// <summary>
    /// 获取计算后的像素值（用于 getComputedStyle）
    /// </summary>
    public float GetComputedPixel(Length length, float reference = 16f, float rootFontSize = 16f,
        float viewportWidth = 0, float viewportHeight = 0)
    {
        if (length is PixelLength p) return p.Value;
        if (length is AutoLength) return float.NaN;
        return length.ToPixels(reference, rootFontSize, viewportWidth, viewportHeight);
    }

    /// <summary>
    /// 格式化长度为 CSS 像素字符串
    /// </summary>
    public string FormatComputedLength(Length length, float reference = 16f)
    {
        var px = GetComputedPixel(length, reference, FontSize, 0, 0);
        if (float.IsNaN(px)) return "auto";
        return $"{px:F1}px";
    }

    /// <summary>
    /// The text a computed style reports for a length: an absolute or font-relative unit
    /// is resolved to pixels (CSS Values 3 §7 — a computed value has no font left to be
    /// relative to), while 'auto', percentages and the intrinsic keywords stay as authored,
    /// which is what their computed value is. Numbers are trimmed the way a reference
    /// engine prints them ("12px", not "12.0px").
    /// <paramref name="percentageBase"/> is the number a property of this element multiplies a
    /// percentage by — the containing block's inline size for a margin or a padding (CSS 2.1
    /// §8.3, §8.5) — and where it is given the computed surface answers that product instead of
    /// the '%' the page wrote (measured: 'margin-top: calc(10px + 1%)' of a 365.625px containing
    /// block is '13.6562px'). A property whose percentage has no base here keeps the authored
    /// text, because inventing one would print a number the layout never used.
    /// </summary>
    public string ComputedLengthCss(Length length, float viewportWidth = 0, float viewportHeight = 0,
        float? percentageBase = null, bool cut = false)
    {
        if (length is AutoLength auto) return auto.ToString();
        if (length is PercentLength percent)
            // The engine keeps a percentage as the fraction it multiplies by, so the printed
            // form has to scale it back to the percent the author wrote ('5%', not '0.05%').
            return percentageBase == null
                ? Acrux.Core.Dom.Animations.CssValueTokenizer.Num((double)percent.Value * 100) + "%"
                : Acrux.Core.Dom.Animations.CssValueTokenizer.Num((double)percent.Value * percentageBase.Value) + "px";
        if (length is IntrinsicLength intrinsic) return intrinsic.ToString();
        // A math expression resolves its own percentages against the base it is handed and its
        // font-relative units through the ambient font, so the first argument is free to be the
        // percentage base; a plain 'em' length reads that same argument as the font size, so the
        // two roles only swap when the expression actually carries a '%'.
        bool resolvesPercentage = percentageBase != null
            && length is MathLength math && math.Expression.Contains('%');
        // A caller that has no viewport of its own gets the one the style was computed against;
        // either way a 'vh' has to become a pixel count before it is printed. The style is also the
        // font the expression's own units are relative to: a priced percentage hands the evaluator
        // a BOX as its reference, and without this context a '1em' would be priced against that box
        // (measured: 'margin-bottom: calc(1em + 5%)' of a 400px containing block is 36px, not 420px).
        using var _fontContext = FontUnitContext.Use(this);
        // 'rem' is a share of the ROOT's font wherever a length is priced (CSS Values 4 §6.3): the
        // element's own size answers for 'em' and the root's for 'rem', so a box of 14px inside a
        // 16px root computes '1rem' as 16px (measured).
        float root = RootFontSize > 0 ? RootFontSize : 16f;
        var px = resolvesPercentage
            ? ((MathLength)length).ToPixelsAgainstPercentageBase(percentageBase!.Value, root,
                viewportWidth > 0 ? viewportWidth : ComputedViewportWidth,
                viewportHeight > 0 ? viewportHeight : ComputedViewportHeight)
            : length.ToPixels(FontSize > 0 ? FontSize : 16f,
                root,
                viewportWidth > 0 ? viewportWidth : ComputedViewportWidth,
                viewportHeight > 0 ? viewportHeight : ComputedViewportHeight);
        return float.IsNaN(px) ? length.ToString()
            : cut
                ? Acrux.Core.Dom.Animations.CssValueTokenizer
                    .NumCut(Acrux.Core.Dom.Animations.CssValueTokenizer.ClampComputedPixels(px)) + "px"
                : Acrux.Core.Dom.Animations.CssValueTokenizer.Num(
                    Acrux.Core.Dom.Animations.CssValueTokenizer.ClampComputedPixels(px)) + "px";
    }

    /// <summary>Turn every length the layout reads into the absolute pixels its computed value means
    /// (CSS Values 3 §7: a computed length has no font left to be relative to). A style that keeps an
    /// 'em' or a 'rem' in a box field is a style the layout cannot see at all: the paths that size a
    /// box match a pixel length, a percentage and 'auto', and anything else quietly becomes 'auto' —
    /// which is how 'width: 1rem' filled its 200px containing block instead of being 16px, and
    /// 'margin-left: 1rem' moved the box by the element's own font (both measured).
    ///
    /// It settles the inheritance question the same fields had: an inherited '1em' belongs to the
    /// font of the element that WROTE it, so a priced pixel is what travels down the tree and the
    /// unit repriced in the child is not (CSS Cascade 5 §3).
    ///
    /// What is left alone is what a computed value genuinely cannot know: 'auto', a percentage, an
    /// intrinsic-size keyword, a far edge, a container-query unit, and a math expression that still
    /// carries a percentage.</summary>
    public void ResolveDefiniteLengths()
    {
        using var _fontContext = FontUnitContext.Use(this);
        Width = Absolute(Width); Height = Absolute(Height);
        Top = Absolute(Top); Right = Absolute(Right);
        Bottom = Absolute(Bottom); Left = Absolute(Left);
        MarginTop = Absolute(MarginTop); MarginRight = Absolute(MarginRight);
        MarginBottom = Absolute(MarginBottom); MarginLeft = Absolute(MarginLeft);
        PaddingTop = Absolute(PaddingTop); PaddingRight = Absolute(PaddingRight);
        PaddingBottom = Absolute(PaddingBottom); PaddingLeft = Absolute(PaddingLeft);
        FlexBasis = Absolute(FlexBasis);
        RowGap = Absolute(RowGap); ColumnGap = Absolute(ColumnGap);
        if (ColumnWidth != null) ColumnWidth = Absolute(ColumnWidth);
    }

    /// <summary>One box length, priced when the element can price it and left as authored when it
    /// cannot.</summary>
    private Length Absolute(Length length)
    {
        switch (length)
        {
            case null:
            case AutoLength:
            case PercentLength:
            case IntrinsicLength:
            case FarEdgeLength:
                return length;
            // A container-query unit resolves against the ambient container, which style resolution
            // publishes; price it to a pixel here so it is definite like any other computed length
            // (CSS Containment 3 §8). With no container in scope ContainerSize falls back to the
            // viewport, and a 'size'-unknown container keeps its authored unit for the layout pass.
            case CqWLength or CqHLength or CqILength or CqBLength or CqMinLength or CqMaxLength
                when ContainerUnitContext.Current is not null:
            {
                float cqPx = length.ToPixels(FontSize > 0 ? FontSize : 16f, RootFontSizeOrInitial,
                    ComputedViewportWidth, ComputedViewportHeight);
                return float.IsNaN(cqPx) || float.IsInfinity(cqPx) ? length : new PixelLength(cqPx);
            }
            // A percentage inside an expression is a share of a box no one has measured yet, and
            // the layout owns it; an expression without one is a number by now.
            case MathLength math when math.Expression.Contains('%'):
                return length;
        }
        float px = length.ToPixels(FontSize > 0 ? FontSize : 16f, RootFontSizeOrInitial,
            ComputedViewportWidth, ComputedViewportHeight);
        return float.IsNaN(px) || float.IsInfinity(px) ? length : new PixelLength(px);
    }

    /// <summary>Copy a per-layer background list so a cloned style never shares a
    /// mutable list with its source. Null stays null (= "no list was authored").</summary>
    private static List<T>? CopyLayerList<T>(List<T>? list) =>
        list == null ? null : new List<T>(list);

    /// <summary>The text a computed style reports for a box size. Same resolution as
    /// <see cref="ComputedLengthCss"/>, plus the clamp a box cannot escape: a negative width
    /// or height has no meaning, so the used value is nothing wide and the reference engine
    /// answers '0px' (measured: 'width: calc(10px - 4em)' computes as '0px'), while a negative
    /// margin keeps its sign because an overlap does mean something.</summary>
    public string ComputedSizeCss(Length length, float viewportWidth = 0, float viewportHeight = 0,
        bool cut = false)
    {
        var text = ComputedLengthCss(length, viewportWidth, viewportHeight, cut: cut);
        return text.StartsWith("-", StringComparison.Ordinal) ? "0px" : text;
    }

    public ComputedStyle Clone()
    {
        var clone = new ComputedStyle
        {
            ComputedViewportWidth = ComputedViewportWidth,
            ComputedViewportHeight = ComputedViewportHeight,
            RootFontSize = RootFontSize,
            Width = Width, Height = Height,
            Top = Top, Left = Left, Right = Right, Bottom = Bottom,
            MarginTop = MarginTop, MarginRight = MarginRight, MarginBottom = MarginBottom, MarginLeft = MarginLeft,
            PaddingTop = PaddingTop, PaddingRight = PaddingRight, PaddingBottom = PaddingBottom, PaddingLeft = PaddingLeft,
            BorderTopWidth = BorderTopWidth, BorderRightWidth = BorderRightWidth,
            BorderBottomWidth = BorderBottomWidth, BorderLeftWidth = BorderLeftWidth,
            AuthoredWidthSlots = AuthoredWidthSlots,
            BorderTopColor = BorderTopColor, BorderRightColor = BorderRightColor,
            BorderBottomColor = BorderBottomColor, BorderLeftColor = BorderLeftColor,
            BorderTopStyle = BorderTopStyle, BorderRightStyle = BorderRightStyle,
            BorderBottomStyle = BorderBottomStyle, BorderLeftStyle = BorderLeftStyle,
            BorderTopLeftRadius = BorderTopLeftRadius, BorderTopRightRadius = BorderTopRightRadius,
            BorderBottomRightRadius = BorderBottomRightRadius, BorderBottomLeftRadius = BorderBottomLeftRadius,
            BorderTopLeftRadiusY = BorderTopLeftRadiusY, BorderTopRightRadiusY = BorderTopRightRadiusY,
            BorderBottomRightRadiusY = BorderBottomRightRadiusY, BorderBottomLeftRadiusY = BorderBottomLeftRadiusY,
            Display = Display, DisplayIsFlowRoot = DisplayIsFlowRoot, DisplayText = DisplayText,
            Position = Position, Float = Float, Clear = Clear,
            FontFamily = FontFamily, FontSize = FontSize, FontSizeIsDefault = FontSizeIsDefault, FontWeight = FontWeight, FontWeightNumber = FontWeightNumber,
            FontStyle = FontStyle, FontStyleObliqueDegrees = FontStyleObliqueDegrees, LineHeight = LineHeight,
            LineHeightIsNormal = LineHeightIsNormal, LineHeightPx = LineHeightPx,
            LineHeightFromMath = LineHeightFromMath,
            Color = Color, BackgroundColor = BackgroundColor, BackgroundImage = BackgroundImage,
            BackgroundPositionX = BackgroundPositionX, BackgroundPositionY = BackgroundPositionY,
            BackgroundRepeat = BackgroundRepeat, BackgroundAttachment = BackgroundAttachment,
            // The per-layer lists are copied (the entries themselves are written once by
            // the parser and treated as immutable afterwards).
            MaskPositionLayers = CopyLayerList(MaskPositionLayers),
            MaskSizeLayers = CopyLayerList(MaskSizeLayers),
            MaskRepeatLayers = CopyLayerList(MaskRepeatLayers),
            MaskClipLayers = CopyLayerList(MaskClipLayers),
            MaskOriginLayers = CopyLayerList(MaskOriginLayers),
            MaskModeLayers = CopyLayerList(MaskModeLayers),
            MaskCompositeLayers = CopyLayerList(MaskCompositeLayers),
            BackgroundPositionLayers = CopyLayerList(BackgroundPositionLayers),
            BackgroundPositionXLayers = CopyLayerList(BackgroundPositionXLayers),
            BackgroundPositionYLayers = CopyLayerList(BackgroundPositionYLayers),
            BackgroundSizeLayers = CopyLayerList(BackgroundSizeLayers),
            BackgroundRepeatLayers = CopyLayerList(BackgroundRepeatLayers),
            BackgroundAttachmentLayers = CopyLayerList(BackgroundAttachmentLayers),
            BackgroundOriginLayers = CopyLayerList(BackgroundOriginLayers),
            BackgroundClipLayers = CopyLayerList(BackgroundClipLayers),
            TextAlign = TextAlign, TextAlignLast = TextAlignLast, TextDecoration = TextDecoration, VerticalAlign = VerticalAlign, VerticalAlignOffsetPx = VerticalAlignOffsetPx,
            VerticalAlignIsAuthored = VerticalAlignIsAuthored,
            WhiteSpace = WhiteSpace, WordBreak = WordBreak, OverflowWrap = OverflowWrap,
            ScrollbarWidth = ScrollbarWidth, ScrollbarGutter = ScrollbarGutter,
            TouchAction = TouchAction, PaintOrder = PaintOrder, VectorEffect = VectorEffect,
            ShapeRendering = ShapeRendering, ColorRendering = ColorRendering,
            ColorInterpolation = ColorInterpolation, ColorInterpolationFilters = ColorInterpolationFilters,
            ImageOrientation = ImageOrientation, TextSecurity = TextSecurity,
            ScrollbarThumbColor = ScrollbarThumbColor,
            ScrollbarTrackColor = ScrollbarTrackColor, ScrollbarCustom = ScrollbarCustom,
            Overflow = Overflow, OverflowX = OverflowX, OverflowY = OverflowY,
            OverflowClipMargin = OverflowClipMargin, OverflowClipMarginBox = OverflowClipMarginBox,
            ScrollMarginTop = ScrollMarginTop, ScrollMarginRight = ScrollMarginRight,
            ScrollMarginBottom = ScrollMarginBottom, ScrollMarginLeft = ScrollMarginLeft,
            ScrollPaddingTop = ScrollPaddingTop, ScrollPaddingRight = ScrollPaddingRight,
            ScrollPaddingBottom = ScrollPaddingBottom, ScrollPaddingLeft = ScrollPaddingLeft,
            CaretShape = CaretShape, TextSizeAdjust = TextSizeAdjust,
            InitialLetter = InitialLetter, LineBreakAuthored = LineBreakAuthored,
            Visibility = Visibility, ZIndex = ZIndex, Cursor = Cursor, Opacity = Opacity,
            BoxShadow = BoxShadow, BackgroundSize = BackgroundSize,
            BackgroundSizeWidth = BackgroundSizeWidth, BackgroundSizeHeight = BackgroundSizeHeight,
            FlexDirection = FlexDirection, FlexWrap = FlexWrap, FlexGrow = FlexGrow,
            FlexShrink = FlexShrink, FlexBasis = FlexBasis, JustifyContent = JustifyContent,
            AlignItems = AlignItems, AlignSelf = AlignSelf,
            MinWidth = MinWidth, MaxWidth = MaxWidth, MinHeight = MinHeight, MaxHeight = MaxHeight,
            BoxSizing = BoxSizing, BoxSizingIsAuthored = BoxSizingIsAuthored,
            BorderCollapse = BorderCollapse,
            ListStyleType = ListStyleType, ListStyleTypeString = ListStyleTypeString,
            ListStyleTypeName = ListStyleTypeName,
            ListStyleImage = ListStyleImage, ListStylePosition = ListStylePosition,
            Transform = Transform, TransformOrigin = TransformOrigin,
            Translate = Translate, Rotate = Rotate, Scale = Scale,
            Perspective = Perspective, PerspectiveOrigin = PerspectiveOrigin,
            BackfaceVisibility = BackfaceVisibility, TransformBox = TransformBox,
            TransformStyle = TransformStyle,
            Transition = Transition, TransitionDelay = TransitionDelay, TransitionDuration = TransitionDuration,
            TransitionProperty = TransitionProperty, TransitionTimingFunction = TransitionTimingFunction,
            Animation = Animation, AnimationName = AnimationName, AnimationDuration = AnimationDuration,
            AnimationTimingFunction = AnimationTimingFunction, AnimationDelay = AnimationDelay,
            AnimationIterationCount = AnimationIterationCount, AnimationDirection = AnimationDirection,
            AnimationFillMode = AnimationFillMode, AnimationPlayState = AnimationPlayState,
            PointerEvents = PointerEvents, UserSelect = UserSelect,
            Direction = Direction, LetterSpacing = LetterSpacing, WordSpacing = WordSpacing,
            LetterSpacingIsNormal = LetterSpacingIsNormal, WordSpacingIsNormal = WordSpacingIsNormal,
            LetterSpacingPercent = LetterSpacingPercent, WordSpacingPercent = WordSpacingPercent,
            ZIndexAffectsStacking = ZIndexAffectsStacking,
            // Carried so a style cloned before adjustment still gets its logical
            // properties re-mapped; replaying an already-mapped pair is idempotent.
            PendingBoxEdgeProperties = PendingBoxEdgeProperties == null
                ? null : new(PendingBoxEdgeProperties),
            TextIndent = TextIndent, TextIndentHanging = TextIndentHanging,
            TextIndentEachLine = TextIndentEachLine,
            TextIndentPercent = TextIndentPercent, TextIndentMath = TextIndentMath, TextTransform = TextTransform,
            TextOverflow = TextOverflow, TextOverflowString = TextOverflowString,
            TextShadow = TextShadow, LineClamp = LineClamp, TextWrap = TextWrap,
            TextDecorationLine = TextDecorationLine, TextDecorationStyle = TextDecorationStyle,
            TextDecorationColor = TextDecorationColor, TextDecorationColorIsAuto = TextDecorationColorIsAuto,
            TextDecorationThickness = TextDecorationThickness,
            TextDecorationThicknessFromFont = TextDecorationThicknessFromFont,
            TextDecorationThicknessPercent = TextDecorationThicknessPercent,
            TextUnderlineOffset = TextUnderlineOffset, TextUnderlineOffsetIsAuto = TextUnderlineOffsetIsAuto,
            TextUnderlineOffsetPercent = TextUnderlineOffsetPercent, BaselineSource = BaselineSource,
            TextUnderlinePosition = TextUnderlinePosition, TextDecorationSkipInk = TextDecorationSkipInk,
            BoxDecorationBreak = BoxDecorationBreak,
            TextEmphasis = TextEmphasis, TextEmphasisColor = TextEmphasisColor, TextEmphasisStyle = TextEmphasisStyle,
            // The echo map is mutable state, so a clone gets its own copy — a cloned style that
            // shared the parent's dictionary would inherit a declaration and then rewrite it.
            Echoed = Echoed is null ? null : new Dictionary<string, string>(Echoed, StringComparer.Ordinal),
            TextEmphasisPosition = TextEmphasisPosition,
            RowGap = RowGap, ColumnGap = ColumnGap,
            RowGapIsNormal = RowGapIsNormal, ColumnGapIsNormal = ColumnGapIsNormal,
            ColumnCount = ColumnCount, ColumnWidth = ColumnWidth, ColumnFill = ColumnFill,
            ColumnRuleWidth = ColumnRuleWidth, ColumnRuleStyle = ColumnRuleStyle,
            ColumnRuleColor = ColumnRuleColor,
            OutlineWidth = OutlineWidth, OutlineColor = OutlineColor, OutlineStyle = OutlineStyle, OutlineOffset = OutlineOffset,
            OutlineStyleIsAuto = OutlineStyleIsAuto,
            TableLayout = TableLayout, CaptionSide = CaptionSide, EmptyCells = EmptyCells, Content = Content,
            CounterIncrement = CounterIncrement, CounterReset = CounterReset, CounterSet = CounterSet, Quotes = Quotes,
            Order = Order, CurrentColorSlots = CurrentColorSlots, AspectRatio = AspectRatio,
            AspectRatioPair = AspectRatioPair, ObjectFit = ObjectFit,
            ObjectPositionX = ObjectPositionX, ObjectPositionY = ObjectPositionY,
            FlexFlow = FlexFlow, AlignContent = AlignContent, JustifyItems = JustifyItems, JustifySelf = JustifySelf,
            AlignItemsCssText = AlignItemsCssText, JustifyContentCssText = JustifyContentCssText,
            AlignSelfCssText = AlignSelfCssText,
            PlaceContent = PlaceContent, PlaceItems = PlaceItems, PlaceSelf = PlaceSelf,
            GridTemplateColumns = GridTemplateColumns, GridTemplateRows = GridTemplateRows, GridTemplateAreas = GridTemplateAreas,
            GridUsedColumnSizes = GridUsedColumnSizes, GridUsedRowSizes = GridUsedRowSizes,
            GridAutoColumns = GridAutoColumns, GridAutoRows = GridAutoRows, GridAutoFlow = GridAutoFlow,
            GridColumnStart = GridColumnStart, GridColumnEnd = GridColumnEnd,
            GridRowStart = GridRowStart, GridRowEnd = GridRowEnd,
            GridColumn = GridColumn, GridRow = GridRow, GridArea = GridArea, Grid = Grid,
            BackgroundClip = BackgroundClip, BackgroundOrigin = BackgroundOrigin, BackgroundBlendMode = BackgroundBlendMode,
            WritingMode = WritingMode, Hyphens = Hyphens, HyphenateCharacter = HyphenateCharacter, TabSize = TabSize, TabSizePx = TabSizePx, ColumnSpanAll = ColumnSpanAll,
            ScrollBehavior = ScrollBehavior, OverscrollBehavior = OverscrollBehavior,
            OverscrollBehaviorX = OverscrollBehaviorX, OverscrollBehaviorY = OverscrollBehaviorY,
            OverflowAnchor = OverflowAnchor, Contain = Contain, ContentVisibility = ContentVisibility,
            ContainIntrinsicWidth = ContainIntrinsicWidth, ContainIntrinsicHeight = ContainIntrinsicHeight,
            ContainIntrinsicWidthIsAuto = ContainIntrinsicWidthIsAuto,
            ContainIntrinsicHeightIsAuto = ContainIntrinsicHeightIsAuto,
            WillChange = WillChange, Appearance = Appearance, NativeThemeFamily = NativeThemeFamily, FieldSizing = FieldSizing, MathStyle = MathStyle, MathShift = MathShift, Clip = Clip, AccentColor = AccentColor, CaretColor = CaretColor,
            ColorScheme = ColorScheme, EffectiveColorScheme = EffectiveColorScheme, ForcedColorAdjust = ForcedColorAdjust,
            ImageRendering = ImageRendering, Isolation = Isolation, MixBlendMode = MixBlendMode,
            Filter = Filter, BackdropFilter = BackdropFilter, ClipPath = ClipPath,
            Mask = Mask, MaskImage = MaskImage, MaskClip = MaskClip, MaskComposite = MaskComposite,
            MaskMode = MaskMode, MaskOrigin = MaskOrigin, MaskPosition = MaskPosition,
            MaskRepeat = MaskRepeat, MaskSize = MaskSize,
            LineBreak = LineBreak, TextJustify = TextJustify, Resize = Resize,
            HangingPunctuation = HangingPunctuation, RubyAlign = RubyAlign, RubyPosition = RubyPosition,
            BorderSpacing = BorderSpacing, BorderRowSpacing = BorderRowSpacing,
            Zoom = Zoom, Orphans = Orphans, Widows = Widows,
            BreakBefore = BreakBefore, BreakAfter = BreakAfter, BreakInside = BreakInside,
            BorderImageSource = BorderImageSource, BorderImageSourceText = BorderImageSourceText,
            BorderImageSlice = BorderImageSlice,
            BorderImageWidth = BorderImageWidth, BorderImageRepeat = BorderImageRepeat, BorderImageOutset = BorderImageOutset,
            FontVariant = FontVariant, FontVariantCaps = FontVariantCaps,
            FontKerning = FontKerning, FontStretch = FontStretch,
            FontSynthesis = FontSynthesis, FontOpticalSizing = FontOpticalSizing,
            FontVariationSettings = FontVariationSettings, FontFeatureSettings = FontFeatureSettings,
            FontSizeAdjust = FontSizeAdjust, FontSizeAdjustTag = FontSizeAdjustTag,
            TextRendering = TextRendering, UnicodeBidi = UnicodeBidi
        };
        foreach (var entry in _declaredOnlyValues) clone._declaredOnlyValues[entry.Key] = entry.Value;
        return clone;
    }

    public bool HasAnyTransform =>
        IsTransformPropertySet(Translate) || IsTransformPropertySet(Rotate) ||
        IsTransformPropertySet(Scale) || IsTransformPropertySet(Transform);

    /// <summary>
    /// Compose the independent transform properties into one transform-function
    /// list. The applied order is translate, rotate, scale, transform, matching
    /// the used-matrix order of CSS Transforms 2 §3. Percentages in 'translate'
    /// resolve against the element's border box.
    /// </summary>
    public string? EffectiveTransform(float borderBoxWidth = 0, float borderBoxHeight = 0)
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var parts = new List<string>();

        if (IsTransformPropertySet(Translate))
        {
            var tokens = Translate!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            float x = ResolveTranslateComponent(tokens.Length > 0 ? tokens[0] : null, borderBoxWidth, FontSize);
            float y = ResolveTranslateComponent(tokens.Length > 1 ? tokens[1] : null, borderBoxHeight, FontSize);
            // The depth is a <length>, never a <length-percentage>, so it has no box to resolve
            // a percentage against; 0 is passed rather than a side that would be meaningless.
            float z = ResolveTranslateComponent(tokens.Length > 2 ? tokens[2] : null, 0f, FontSize);
            string xs = x.ToString(ci), ys = y.ToString(ci), zs = z.ToString(ci);
            parts.Add(z != 0 ? $"translate3d({xs}px,{ys}px,{zs}px)" : $"translate({xs}px,{ys}px)");
        }

        if (IsTransformPropertySet(Rotate))
        {
            // rotate: <angle> | [ x | y | z | <number>{3} ] <angle>
            var tokens = Rotate!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string angle = tokens[^1];
            if (tokens.Length == 2)
            {
                parts.Add(tokens[0].ToLowerInvariant() switch
                {
                    "x" => $"rotateX({angle})",
                    "y" => $"rotateY({angle})",
                    _ => $"rotate({angle})",
                });
            }
            else if (tokens.Length == 4)
            {
                parts.Add($"rotate3d({tokens[0]},{tokens[1]},{tokens[2]},{angle})");
            }
            else
            {
                parts.Add($"rotate({angle})");
            }
        }

        if (IsTransformPropertySet(Scale))
        {
            var tokens = Scale!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            float sx = ResolveScaleComponent(tokens.Length > 0 ? tokens[0] : null);
            float sy = tokens.Length > 1 ? ResolveScaleComponent(tokens[1]) : sx;
            parts.Add($"scale({sx.ToString(ci)},{sy.ToString(ci)})");
        }

        if (IsTransformPropertySet(Transform))
            parts.Add(Acrux.Core.Css.TransformParser.ResolveTranslatePercentages(Transform!.Trim(), borderBoxWidth, borderBoxHeight));

        return parts.Count > 0 ? string.Join(" ", parts) : null;
    }

    private static bool IsTransformPropertySet(string? value) =>
        !string.IsNullOrWhiteSpace(value) && !value.Trim().Equals("none", StringComparison.OrdinalIgnoreCase);

    private static float ResolveTranslateComponent(string? token, float reference, float fontSize)
    {
        if (string.IsNullOrEmpty(token))
            return 0;
        if (token.EndsWith('%') &&
            float.TryParse(token[..^1], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var pct))
            return pct / 100f * reference;
        // A font-relative unit resolves against the box's own font, not against a default
        // someone guessed at: 'translate: 1em' moves a 20px-text box by 20px.
        float medium = fontSize > 0f && !float.IsNaN(fontSize) ? fontSize : Length.FontSizeMedium;
        var px = Length.Parse(token).ToPixels(medium, Length.FontSizeMedium, 0f, 0f);
        return float.IsNaN(px) ? 0 : px;
    }

    private static float ResolveScaleComponent(string? token)
    {
        if (string.IsNullOrEmpty(token))
            return 1;
        if (token.EndsWith('%') &&
            float.TryParse(token[..^1], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var pct))
            return pct / 100f;
        return float.TryParse(token, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 1;
    }

    public static ComputedStyle CreateDefault() => new();
}

public enum DisplayType { Block, Inline, InlineBlock, Flex, InlineFlex, Grid, InlineGrid, ListItem, Table, InlineTable, TableRow, TableRowGroup, TableHeaderGroup, TableFooterGroup, TableCell, TableCaption, TableColumnGroup, TableColumn, Ruby, RubyText, Contents, None }
public enum PositionType { Static, Relative, Absolute, Fixed, Sticky }
public enum FloatType { None, Left, Right, InlineStart, InlineEnd }
public enum ClearType { None, Left, Right, Both, InlineStart, InlineEnd }

/// <summary>
/// The float/clear keyword grammar and the logical-to-physical resolution.
/// <para>
/// CSS Logical Properties 1 §8 adds <c>inline-start</c> / <c>inline-end</c> to both
/// properties. They are <em>computed</em> as authored — the reference engine reports
/// <c>float: inline-start</c> from <c>getComputedStyle</c> — and only the <em>used</em>
/// value is physical, resolved against the element's own inline direction. So the
/// computed style keeps the logical keyword and every layout consumer has to go
/// through <see cref="ToPhysical(FloatType,bool)"/> / <see cref="ToPhysical(ClearType,bool)"/>.
/// </para>
/// <para>
/// The keyword sets live here because float and clear were parsed in three separate
/// places (applier, legacy cascade, pseudo-element style application); a fourth list
/// would be the same bug again.
/// </para>
/// </summary>
public static class CssFloatKeywords
{
    public static bool TryParseFloat(string value, out FloatType result)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "none": result = FloatType.None; return true;
            case "left": result = FloatType.Left; return true;
            case "right": result = FloatType.Right; return true;
            case "inline-start": result = FloatType.InlineStart; return true;
            case "inline-end": result = FloatType.InlineEnd; return true;
            // 'none' is 'float''s own initial and a declaration the reference engine keeps
            // (measured: 'float: none' reads back 'none' and computes 'none', where the engine
            // used to drop it and answer the empty string).
            default: result = FloatType.None; return false;
        }
    }

    public static bool TryParseClear(string value, out ClearType result)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "left": result = ClearType.Left; return true;
            case "right": result = ClearType.Right; return true;
            case "both": result = ClearType.Both; return true;
            case "inline-start": result = ClearType.InlineStart; return true;
            case "inline-end": result = ClearType.InlineEnd; return true;
            // CSS 2.1 §10.5.2's own keyword, which the reference engine still takes: 'clear: none'
            // is a declaration and not a dropped one (measured), so the parse has to say so too.
            case "none": result = ClearType.None; return true;
            default: result = ClearType.None; return false;
        }
    }

    public static FloatType ToPhysical(this FloatType value, bool rightToLeft) => value switch
    {
        FloatType.InlineStart => rightToLeft ? FloatType.Right : FloatType.Left,
        FloatType.InlineEnd => rightToLeft ? FloatType.Left : FloatType.Right,
        _ => value,
    };

    public static ClearType ToPhysical(this ClearType value, bool rightToLeft) => value switch
    {
        ClearType.InlineStart => rightToLeft ? ClearType.Right : ClearType.Left,
        ClearType.InlineEnd => rightToLeft ? ClearType.Left : ClearType.Right,
        _ => value,
    };

    public static string ToCssString(this FloatType value) => value switch
    {
        FloatType.Left => "left", FloatType.Right => "right",
        FloatType.InlineStart => "inline-start", FloatType.InlineEnd => "inline-end",
        _ => "none",
    };

    public static string ToCssString(this ClearType value) => value switch
    {
        ClearType.Left => "left", ClearType.Right => "right", ClearType.Both => "both",
        ClearType.InlineStart => "inline-start", ClearType.InlineEnd => "inline-end",
        _ => "none",
    };
}
/// <summary>CSS 2.1 §8.5.1's styles, and the two that draw nothing: 'hidden' is a style of its own
/// (it wins the collapsing-border comparison 'none' loses, and the computed value prints it), but no
/// line is painted for it — so every consumer that asks whether a border is there asks this way.</summary>
public enum BorderStyle { None, Solid, Dashed, Dotted, Double, Groove, Ridge, Inset, Outset, Hidden }

/// <summary>The shape one rounded corner's curve takes (CSS Borders 4 §5): a circular arc
/// ('round', the default), a straight bevel, a concave 'scoop', a square cut 'notch' or a sharp
/// 'square'. Only meaningful when the corner has a non-zero border-radius.</summary>
public enum CornerShape { Round, Bevel, Scoop, Notch, Square }
public enum FontWeight
{
    Thin = 100, ExtraLight = 200, Light = 300, Normal = 400, Medium = 500,
    SemiBold = 600, Bold = 700, ExtraBold = 800, Black = 900,
}
public enum FontStyleType { Normal, Italic, Oblique }
public enum TextAlignType { Start, End, Left, Right, Center, Justify }

public enum TextAlignLastType { Auto, Start, End, Left, Right, Center, Justify }
public enum TextDecorationType { None, Underline, Overline, LineThrough }
public enum VerticalAlignType { Baseline, Top, Middle, Bottom, Sub, Super, TextTop, TextBottom, Inherit, Percentage, Length }
public enum WhiteSpaceMode { Normal, Nowrap, Pre, PreWrap, PreLine, BreakSpaces }

/// <summary>'white-space-collapse' (CSS Text 4 §3.2). 'Discard' only comes from the
/// longhand — no 'white-space' shorthand keyword produces it. 'BreakSpaces' is not in
/// the CSS Text 4 grammar, but the reference engine exposes it here anyway, because
/// 'pre-wrap' and 'break-spaces' otherwise share one identical triple and the
/// shorthand could not round-trip through the longhands.</summary>
public enum WhiteSpaceCollapseType { Collapse, Preserve, PreserveBreaks, Discard, BreakSpaces }

/// <summary>'text-wrap-mode' (CSS Text 4 §4.1), the wrapping half of 'white-space'.</summary>
public enum TextWrapModeType { Wrap, NoWrap }

/// <summary>'text-wrap-style' (CSS Text 4 §4.3). 'Balanced' is the standard keyword;
/// 'Pretty' is the browser-specific one that 'text-wrap: pretty' maps to.</summary>
public enum TextWrapStyleType { Auto, Stable, Balanced, Pretty }
public enum WordBreakMode { Normal, BreakAll, BreakWord, KeepAll, AutoPhrase }
public enum OverflowWrapMode { Normal, BreakWord, Anywhere }
/// <summary>CSS Overflow 3 §3.3. 'Clip' is NOT a scroll container and, unlike every
/// other non-visible value, it does not establish a block formatting context
/// (CSS Overflow 3 §4.1) — the two differences from 'Hidden' that a naive alias loses.</summary>
public enum OverflowType { Visible, Clip, Hidden, Scroll, Auto }

/// <summary>'overflow-clip-margin' keyword forms (CSS Overflow 3 §4.1).</summary>
public enum OverflowClipMarginBox { ContentBox, PaddingBox, BorderBox }
public enum VisibilityType { Visible, Hidden, Collapse }
public enum FlexDirectionType { Row, RowReverse, Column, ColumnReverse }
public enum FlexWrapType { NoWrap, Wrap, WrapReverse }
public enum JustifyContentType { FlexStart, FlexEnd, Center, SpaceBetween, SpaceAround, SpaceEvenly }
public enum AlignItemsType { Stretch, FlexStart, FlexEnd, Center, Baseline }
public enum AlignSelfType { Auto, Stretch, FlexStart, FlexEnd, Center, Baseline }
public enum BackgroundRepeat { Repeat, RepeatX, RepeatY, NoRepeat, Round, Space }

/// <summary>One entry of a comma-separated 'background-position' list.</summary>
public sealed class BackgroundPositionLayer
{
    public Length? X;
    public Length? Y;
}

/// <summary>One entry of a comma-separated 'background-size' list.</summary>
public sealed class BackgroundSizeLayer
{
    public BackgroundSizeType Type = BackgroundSizeType.Auto;
    public Length? Width;
    public Length? Height;
}

/// <summary>One entry of a comma-separated 'background-repeat' list. The longhand
/// takes one or two keywords: one applies to both axes, two are x-then-y.</summary>
public sealed class BackgroundRepeatPair
{
    public BackgroundRepeat X = BackgroundRepeat.Repeat;
    public BackgroundRepeat Y = BackgroundRepeat.Repeat;
}
public enum BackgroundAttachment { Scroll, Fixed, Local }
public enum BoxSizingType { ContentBox, BorderBox }
/// <summary>'list-style-type' values (CSS Lists 3 §5 plus the counter styles of
/// §A.2). The symbolic ones paint a fixed glyph; the rest are counters.</summary>
public enum ListStyleType
{
    Disc, Circle, Square, Decimal, DecimalLeadingZero, LowerRoman, UpperRoman,
    LowerAlpha, UpperAlpha,
    LowerLatin, UpperLatin, LowerGreek, UpperGreek, Armenian, UpperArmenian, LowerArmenian,
    Georgian, Hebrew, EthiopicNumeric, DisclosureOpen, DisclosureClosed,
    Hiragana, Katakana, HiraganaIroha, KatakanaIroha, CjkDecimal, CjkIdeographic,
    CjkEarthlyBranch, CjkHeavenlyStem, SimpChineseInformal, SimpChineseFormal,
    TradChineseInformal, TradChineseFormal, JapaneseInformal, JapaneseFormal,
    KoreanHangulFormal, KoreanHanjaInformal, KoreanHanjaFormal,
    Thai, Lao, Khmer, Myanmar, Mongolian, Gujarati, Gurmukhi, Kannada, Malayalam,
    Oriya, Tibetan,
    ArabicIndic, Persian, Devanagari, Bengali, Tamil, Telugu, CanadianAboriginal,
    Symbol,
    /// <summary>A quoted string marker, e.g. list-style-type: "--&gt;".</summary>
    String,
    None,
    /// <summary>A &lt;custom-ident&gt; naming an @counter-style rule; the name is kept in
    /// ListStyleTypeName and resolved against the document's registry.</summary>
    Custom,
}
public enum ListStylePosition { Inside, Outside }

public static class LengthExtensions
{
    public static string ToCssString(this Length? length)
    {
        if (length == null) return "0px";
        try
        {
            return length.ToString();
        }
        catch
        {
            return "0px";
        }
    }
}

public enum BackgroundSizeType { Auto, Cover, Contain, Length }
public enum ObjectFitType { Fill, Contain, Cover, None, ScaleDown }
public enum OverflowAnchorType { Auto, None }

/// <summary>
/// CSS Containment 3 §2. 'contain' takes a keyword *list*, so the computed value is a
/// flag set and not one of six states: 'size layout' and 'layout paint style' are both
/// legal and behave as the union of their keywords. 'content' and 'strict' are the two
/// shorthands that name a whole set. Measured against the reference engine, the sets split
/// exactly on these lines: layout/paint give a formatting context, a stacking context and
/// a clip, while size/style give none of them.
/// </summary>
[Flags]
public enum ContainType
{
    None = 0,
    Size = 1 << 0,
    Layout = 1 << 1,
    Style = 1 << 2,
    Paint = 1 << 3,
    /// <summary>CSS Containment 3 §2.3: size containment along the inline axis only. It is its
    /// own bit rather than an alias for <see cref="Size"/>, because the axes differ: the block
    /// size of an 'inline-size' box still comes from its contents.</summary>
    InlineSize = 1 << 4,
    Content = Layout | Style | Paint,
    Strict = Size | Layout | Style | Paint,
}

public enum ContentVisibilityType { Visible, Auto, Hidden }

/// <summary>
/// CSS Fonts 4 §6.1: which faces the engine may invent when the family does not have one.
/// 'auto' is the initial value and means all three; 'none' is the empty set, so the flag
/// type is a plain union with no bit for 'auto' itself. 'bold' and 'italic'/'oblique' are
/// the compatibility spellings of 'weight' and 'style' in the same grammar.
/// </summary>
[Flags]
public enum FontSynthesisType
{
    None = 0,
    Weight = 1 << 0,
    Style = 1 << 1,
    SmallCaps = 1 << 2,
    Auto = Weight | Style | SmallCaps,
}
public enum ScrollBehaviorType { Auto, Smooth }
public enum OverscrollBehaviorType { Auto, Contain, None }
public enum ImageRenderingType { Auto, CrispEdges, Pixelated, WebkitOptimizeContrast }
public enum IsolationType { Auto, Isolate }
public enum MixBlendModeType { Normal, Multiply, Screen, Overlay, Darken, Lighten, ColorDodge, ColorBurn, HardLight, SoftLight, Difference, Exclusion, Hue, Saturation, Color, Luminosity, PlusLighter }
public enum LineBreakType { Auto, Loose, Normal, Strict, Anywhere }
public enum TextJustifyType { Auto, InterWord, InterCharacter, None }
public enum HyphensType { None, Manual, Auto }
/// <summary>Writing Modes 4 §3. The two sideways modes write the block axis the way vertical
/// modes do and turn the glyphs 90 degrees on their sides; this engine lays them out as the
/// vertical mode they share a block axis with (issue #280), but the value, the inherited value and
/// the computed value all keep the spelling the page used (measured: 'sideways-lr' reads back
/// 'sideways-lr', and 'tb' reads back as the 'vertical-rl' it is short for).</summary>
public enum WritingModeType { HorizontalTb, VerticalRl, VerticalLr, SidewaysLr, SidewaysRl }
/// <summary>'resize' (CSS UI 4 §7.2). The two logical directions are what a page writes in a
/// bidirectional layout; the engine drags a handle along the physical axis the pair resolves to,
/// which is what the four start/end spellings would have needed a direction for (measured: this
/// engine's reference accepts only none/both/horizontal/vertical/block/inline).</summary>
public enum ResizeType { None, Both, Horizontal, Vertical, Block, Inline }

/// <summary>'field-sizing' (CSS Form Control sizing): 'normal' keeps the widget's rendered
/// size, 'content' sizes the control from its own content.</summary>
/// <summary>'field-sizing' (CSS Form Control Size Adjustment): 'fixed' keeps the widget's own
/// size, 'content' lets it grow with the text inside it, and 'normal' is the spelling the earlier
/// draft of the property carried — which this engine still answers as 'fixed', the value the
/// reference engine gives a control with nothing written on it (measured).</summary>
public enum FieldSizingType { Fixed, Normal, Content }
public enum ForcedColorAdjustType { Auto, None, PreserveParentColor }
public enum TextOverflowType { Clip, Ellipsis }
public enum ColorSchemeType { Normal, Light, Dark, Only }
public enum BackgroundClipType { BorderBox, PaddingBox, ContentBox, Text }
public enum BackgroundOriginType { PaddingBox, BorderBox, ContentBox }
public enum BackgroundBlendModeType { Normal, Multiply, Screen, Overlay, Darken, Lighten, ColorDodge, ColorBurn, HardLight, SoftLight, Difference, Exclusion, Hue, Saturation, Color, Luminosity }
/// <summary>'text-decoration-line' (CSS Text Decoration 4 §2.1). The property accepts a
/// space-separated list, so the values are flags: 'underline overline' carries both bits.</summary>
[Flags]
/// <summary>'text-decoration-line' (CSS Text Decoration 4 §2.1). The last three are the lines a
/// page asks for by name and that this engine paints no line for: <c>blink</c> is a line the
/// reference engine computes and never draws, and <c>spelling-error</c>/<c>grammar-error</c> each
/// stand alone (measured: 'underline spelling-error' is no value at all). None of the three
/// propagates — a child of a 'spelling-error' element computes 'none' (measured), which follows
/// from the painter having no line to draw for them.</summary>
public enum TextDecorationLineType
{
    None = 0, Underline = 1 << 0, Overline = 1 << 1, LineThrough = 1 << 2,
    Blink = 1 << 3, SpellingError = 1 << 4, GrammarError = 1 << 5,
}

public static class TextDecorationLineExtensions
{
    public static bool HasUnderline(this TextDecorationLineType line) => (line & TextDecorationLineType.Underline) != 0;
    public static bool HasOverline(this TextDecorationLineType line) => (line & TextDecorationLineType.Overline) != 0;
    public static bool HasLineThrough(this TextDecorationLineType line) => (line & TextDecorationLineType.LineThrough) != 0;
}

public enum TextDecorationStyleType { Solid, Double, Dotted, Dashed, Wavy }

/// <summary>'text-decoration-skip-ink' (CSS Text Decoration 4 §2.1): <c>none</c> asks for an
/// unbroken line, <c>auto</c> breaks it around the ink of the glyphs it crosses where the font
/// says that is safe, and <c>all</c> does the same for every script. The painter draws one line or
/// a skipped one, so it reads the two skipped spellings as one (measured: all three are stored and
/// echoed as written, while 'space', 'leading' and 'trailing' are refused).</summary>
public enum TextDecorationSkipInkType { Auto, None, All }

/// <summary>'text-underline-position' (CSS Text Decoration 4 §3.2). A vertical choice
/// (auto / under / from-font) and an optional horizontal one (left / right) combine, so the
/// type is a set of flags: 'under left' is both. 'auto' is its own value and does not pair with
/// a horizontal edge, and 'alphabetic' is not a value this reference engine takes.</summary>
[Flags]
public enum TextUnderlinePositionType { Auto = 1, Under = 2, FromFont = 4, Left = 8, Right = 16 }

/// <summary>'box-decoration-break' values (CSS Fragmentation 3 §4.2).</summary>
public enum BoxDecorationBreakType { Slice, Clone }

/// <summary>
/// A single applied text decoration, as derived from a style's text-decoration
/// properties. Mirrors AppliedTextDecoration in core/style/applied_text_decoration.h.
/// </summary>
public sealed class AppliedTextDecoration
{
    public TextDecorationLineType Line { get; }
    public TextDecorationStyleType Style { get; set; }
    public SKColor Color { get; set; }
    /// <summary>Resolved thickness in px; NaN means 'auto'.</summary>
    public float Thickness { get; }
    public bool ThicknessFromFont { get; }
    public float UnderlineOffset { get; }
    public bool UnderlineOffsetIsAuto { get; }
    public TextUnderlinePositionType UnderlinePosition { get; }
    public bool SkipInk { get; }
    /// <summary>Font size of the box that originated the decoration: a propagated
    /// line keeps the originating box's metrics (CSS Text Decoration 4 §5.1).</summary>
    public float OriginFontSize { get; }

    public AppliedTextDecoration(TextDecorationLineType line, TextDecorationStyleType style, SKColor color,
        float thickness, bool thicknessFromFont, float underlineOffset, bool underlineOffsetIsAuto,
        TextUnderlinePositionType underlinePosition, bool skipInk, float originFontSize)
    {
        Line = line;
        Style = style;
        Color = color;
        Thickness = thickness;
        ThicknessFromFont = thicknessFromFont;
        UnderlineOffset = underlineOffset;
        UnderlineOffsetIsAuto = underlineOffsetIsAuto;
        UnderlinePosition = underlinePosition;
        SkipInk = skipInk;
        OriginFontSize = originFontSize;
    }

    public bool HasUnderline => Line.HasUnderline();
    public bool HasOverline => Line.HasOverline();
    public bool HasLineThrough => Line.HasLineThrough();

    public override string ToString() => $"{Line} ({Style}) R={Color.Red} G={Color.Green} B={Color.Blue}";
}
public enum GridAutoFlowType { Row, Column, Dense, ColumnDense }
public enum ZoomType { Normal, Reset }

public record BoxShadowValue(SKColor Color, float OffsetX, float OffsetY, float BlurRadius, float Spread, bool Inset = false, bool ColorIsCurrentColor = false);
public record TextShadowValue(SKColor Color, float OffsetX, float OffsetY, float BlurRadius,
    bool ColorIsCurrentColor = false);

public enum ReflectionDirectionType
{
    ReflectionAbove,
    ReflectionBelow,
    ReflectionLeft,
    ReflectionRight,
}

/// <summary>
/// The computed -webkit-box-reflect value. Mirrors StyleReflection in
/// core/style/style_reflection.h: a direction, an offset and an optional
/// mask nine-piece image.
/// </summary>
public sealed class StyleReflection
{
    public ReflectionDirectionType Direction { get; set; } = ReflectionDirectionType.ReflectionBelow;
    public Length? Offset { get; set; }
    public bool HasMask { get; set; }
}

public class BoxDimensions
{
    public ComputedStyle? Style { get; set; }
    public Element? Element { get; set; }

    public float MarginTop { get; set; }
    public float MarginRight { get; set; }
    public float MarginBottom { get; set; }
    public float MarginLeft { get; set; }

    public float BorderTopWidth { get; set; }
    public float BorderRightWidth { get; set; }
    public float BorderBottomWidth { get; set; }
    public float BorderLeftWidth { get; set; }

    public float PaddingTop { get; set; }
    public float PaddingRight { get; set; }
    public float PaddingBottom { get; set; }
    public float PaddingLeft { get; set; }

    public static BoxDimensions FromStyle(ComputedStyle style)
    {
        float fontSize = style.FontSize > 0 ? style.FontSize : 16f;
        return new BoxDimensions
        {
            MarginTop = GetPixelFromLength(style.MarginTop, fontSize, 16f, 0, 0),
            MarginRight = GetPixelFromLength(style.MarginRight, fontSize, 16f, 0, 0),
            MarginBottom = GetPixelFromLength(style.MarginBottom, fontSize, 16f, 0, 0),
            MarginLeft = GetPixelFromLength(style.MarginLeft, fontSize, 16f, 0, 0),
            BorderTopWidth = style.BorderTopWidth,
            BorderRightWidth = style.BorderRightWidth,
            BorderBottomWidth = style.BorderBottomWidth,
            BorderLeftWidth = style.BorderLeftWidth,
            PaddingTop = GetPixelFromLength(style.PaddingTop, fontSize, 16f, 0, 0),
            PaddingRight = GetPixelFromLength(style.PaddingRight, fontSize, 16f, 0, 0),
            PaddingBottom = GetPixelFromLength(style.PaddingBottom, fontSize, 16f, 0, 0),
            PaddingLeft = GetPixelFromLength(style.PaddingLeft, fontSize, 16f, 0, 0)
        };
    }

    private static float GetPixelFromLength(Length length, float reference, float rootFontSize, float viewportWidth, float viewportHeight)
    {
        if (length == null) return 0;
        try
        {
            var px = length.ToPixels(reference, rootFontSize, viewportWidth, viewportHeight);
            if (!float.IsNaN(px)) return px;
        }
        catch
        {
            // ignore and fallback
        }
        return Length.ToPixelsOrDefault(length, reference > 0 ? reference : rootFontSize);
    }

    public float TotalWidth => MarginLeft + BorderLeftWidth + PaddingLeft + MarginRight + BorderRightWidth + PaddingRight;
    public float TotalHeight => MarginTop + BorderTopWidth + PaddingTop + MarginBottom + BorderBottomWidth + PaddingBottom;
}

public class LayoutBox
{
    public SKRect MarginBox { get; set; }
    public SKRect BorderBox { get; set; }
    public SKRect PaddingBox { get; set; }
    public SKRect ContentBox { get; set; }

    public float LineHeight { get; set; } = 16;
    public List<LayoutBox> Children { get; } = new();
    public LayoutBox? Parent { get; set; }
    public int? ZIndex { get; set; }
    public BoxDimensions? Dimensions { get; set; }

    public float Width => ContentBox.Width;
    public float Height => ContentBox.Height;

    public LayoutBox? ContainingBlock { get; set; }

    /// <summary>CSS Content Distribution 1 §4: 'content-visibility: hidden' keeps the box's
    /// own background and border but its contents — its text and every descendant — are not
    /// rendered. Layout is unaffected, which is why the flag lives on the box and not on the
    /// style.</summary>
    public bool ContentsNotRendered { get; set; }

    /// <summary>True for the whole subtree below such a box: nothing in it paints, not even
    /// its own decoration.</summary>
    public bool InHiddenSubtree { get; set; }

    public LayoutBox? NextSibling
    {
        get
        {
            if (Parent == null) return null;
            var siblings = Parent.Children;
            int idx = siblings.IndexOf(this);
            return idx >= 0 && idx + 1 < siblings.Count ? siblings[idx + 1] : null;
        }
    }

    public List<LineBox>? Lines { get; set; }
    public List<InlineRun>? LineRuns { get; set; }
    public bool IsFloating { get; set; }
    public FloatType Float { get; set; }

    public bool IsScrollContainer { get; set; }
    public float ScrollContentWidth { get; set; }
    public float ScrollContentHeight { get; set; }
    public float ScrollX { get; set; }
    public float ScrollY { get; set; }
    public float TargetScrollX { get; set; } = float.NaN;
    public float TargetScrollY { get; set; } = float.NaN;
    public bool IsSmoothScrollingX { get; set; }
    public bool IsSmoothScrollingY { get; set; }
    public float ScrollVelX { get; set; }
    public float ScrollVelY { get; set; }
    public float SnapTargetX { get; set; }
    public float SnapTargetY { get; set; }
    public bool IsBouncingX { get; set; }
    public bool IsBouncingY { get; set; }

    public bool IsSticky { get; set; }
    public float StickyTop { get; set; }
    public float StickyLeft { get; set; }
    public float StickyOffsetX { get; set; }
    public float StickyOffsetY { get; set; }

    public bool IsMultiColumn { get; set; }
    public int ColumnCount { get; set; }
    public float ColumnWidth { get; set; }
    public float ColumnGapSize { get; set; }
    public List<LayoutBox>? Columns { get; set; }

    public SKRect AlignToDevice(SKCanvas canvas)
    {
        try
        {
            var m = canvas.TotalMatrix;
            float sx = MathF.Abs(m.ScaleX);
            float sy = MathF.Abs(m.ScaleY);
            if (sx <= 0) sx = 1f;
            if (sy <= 0) sy = 1f;

            float left = MathF.Round(MarginBox.Left * sx) / sx;
            float top = MathF.Round(MarginBox.Top * sy) / sy;
            float right = MathF.Round(MarginBox.Right * sx) / sx;
            float bottom = MathF.Round(MarginBox.Bottom * sy) / sy;
            return new SKRect(left, top, right, bottom);
        }
        catch
        {
            return MarginBox;
        }
    }
}

public class InlineRun
{
    public string Text { get; set; } = string.Empty;
    public float X { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public float Baseline { get; set; }
    public Node? Node { get; set; }
    public bool IsText { get; set; }
    public SKColor? Color { get; set; }
    public float? FontSize { get; set; }
    public string? FontFamily { get; set; }
    public FontWeight FontWeight { get; set; } = FontWeight.Normal;
}

public class LineBox
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public float Baseline { get; set; }
    public float TextAlignOffsetX { get; set; }
    /// <summary>The element whose forced break closed this line box; see <c>BoxLine.ForcedBreakOwner</c>.
    /// Nothing paints from it — it exists so an inline element's client rects can report the
    /// zero-width fragment the reference engine gives a break.</summary>
    public Element? ForcedBreakOwner { get; set; }
    public List<InlineRun> Runs { get; } = new();
}

public class PaintContext
{
    public float CurrentX { get; set; }
    public float CurrentY { get; set; }
    public float AvailableWidth { get; set; }
    public List<LineBox> Lines { get; } = new();
    public LineBox CurrentLine { get; set; } = new();
    public float MaxLineHeight { get; set; } = 16;
    public bool NeedsNewLine { get; set; }
}

// ===== 新增 CSS 枚举格式化器（修复问题5） =====
public static class CssEnumFormatter
{
    /// <summary>'display' as a CSS keyword. Derived rather than listed: the hand-written
    /// table had every multi-word member wrong ('TableCell' came out as "tablecell"), and the
    /// same drift keeps happening wherever an enum name is lowercased by hand.</summary>
    public static string ToCssString(this DisplayType display) =>
        CssKeywordFromEnum(display.ToString());

    /// <summary>CamelCase enum member → kebab-case CSS keyword: TableCell → "table-cell",
    /// RowReverse → "row-reverse", InlineBlock → "inline-block", Contents → "contents".
    /// 'nowrap' is the one keyword in this set that is not a hyphenation of its member name
    /// (measured: the reference engine reports 'nowrap', never 'no-wrap').</summary>
    public static string CssKeywordFromEnum(string member)
    {
        if (member == "NoWrap") return "nowrap";
        return System.Text.RegularExpressions.Regex.Replace(member, "([a-z0-9])([A-Z])", "$1-$2").ToLowerInvariant();
    }

    public static string ToCssString(this BoxSizingType boxSizing) => boxSizing switch
    {
        BoxSizingType.ContentBox => "content-box",
        BoxSizingType.BorderBox => "border-box",
        _ => boxSizing.ToString().ToLowerInvariant()
    };

    public static string ToCssString(this PositionType position) => position switch
    {
        _ => position.ToString().ToLowerInvariant()
    };

    public static string ToCssString(this BorderStyle style) => style switch
    {
        _ => style.ToString().ToLowerInvariant()
    };

    /// <summary>Whether a border edge with this style puts any ink on the page. 'hidden' is the one
    /// style that is present but paints nothing (CSS 2.1 §8.5.1).</summary>
    public static bool IsDrawn(this BorderStyle style) => style is not (BorderStyle.None or BorderStyle.Hidden);

    /// <summary>Whether the writing mode puts the block axis on the vertical — which is what every
    /// consumer that has no sideways support asks (the two sideways modes flow like the vertical
    /// modes that share their block direction; only the glyph rotation is missing, issue #280).</summary>
    public static bool IsVertical(this WritingModeType mode) => mode is not WritingModeType.HorizontalTb;

    /// <summary>The physical writing mode a sideways mode flows in, for the layout paths that can
    /// only do one of the three.</summary>
    public static WritingModeType VerticalEquivalent(this WritingModeType mode) => mode switch
    {
        WritingModeType.SidewaysLr => WritingModeType.VerticalLr,
        WritingModeType.SidewaysRl => WritingModeType.VerticalRl,
        _ => mode,
    };
}