namespace Acrux.Core.Css.Properties;

/// <summary>All CSS property IDs, mirroring Blink's CSSPropertyID enum.</summary>
public enum CssPropertyId
{
    Variable = -1,
    Invalid = 0,
    Color,
    Direction,
    Display,
    Font,
    FontFamily,
    FontSize,
    FontStyle,
    FontWeight,
    FontVariant,
    FontStretch,
    FontKerning,
    FontVariantCaps,
    FontVariantEastAsian,
    FontVariantLigatures,
    FontVariantNumeric,
    FontVariantPosition,
    FontLanguageOverride,
    FontFeatureSettings,
    FontVariationSettings,
    FontOpticalSizing,
    FontSynthesis,
    FontSynthesisWeight,
    FontSynthesisStyle,
    FontSynthesisSmallCaps,
    FontSizeAdjust,
    LineHeight,
    TextAlign,
    TextAlignLast,
    TextCombineUpright,
    TextDecoration,
    TextDecorationColor,
    TextDecorationLine,
    TextDecorationSkipInk,
    TextDecorationStyle,
    TextDecorationThickness,
    TextEmphasis,
    TextEmphasisColor,
    TextEmphasisPosition,
    TextEmphasisStyle,
    TextIndent,
    TextJustify,
    TextOrientation,
    TextOverflow,
    TextRendering,
    TextShadow,
    TextTransform,
    TextUnderlineOffset,
    TextUnderlinePosition,
    TextWrap,
    WhiteSpace,
    WordBreak,
    WordSpacing,
    WordWrap,
    OverflowWrap,
    LetterSpacing,
    VerticalAlign,
    Visibility,
    WritingMode,
    Background,
    BackgroundAttachment,
    BackgroundBlendMode,
    BackgroundClip,
    BackgroundColor,
    BackgroundImage,
    BackgroundOrigin,
    BackgroundPosition,
    BackgroundPositionX,
    BackgroundPositionY,
    BackgroundRepeat,
    BackgroundSize,
    Border,
    BorderBottom,
    BorderBottomColor,
    BorderBottomLeftRadius,
    BorderBottomRightRadius,
    BorderBottomStyle,
    BorderBottomWidth,
    BorderCollapse,
    BorderColor,
    BorderImage,
    BorderImageOutset,
    BorderImageRepeat,
    BorderImageSlice,
    BorderImageSource,
    BorderImageWidth,
    BorderLeft,
    BorderLeftColor,
    BorderLeftStyle,
    BorderLeftWidth,
    BorderRadius,
    BorderRight,
    BorderRightColor,
    BorderRightStyle,
    BorderRightWidth,
    BorderSpacing,
    BorderStyle,
    BorderTop,
    BorderTopColor,
    BorderTopLeftRadius,
    BorderTopRightRadius,
    BorderTopStyle,
    BorderTopWidth,
    BorderWidth,
    Outline,
    OutlineColor,
    OutlineOffset,
    OutlineStyle,
    OutlineWidth,
    Overflow,
    OverflowX,
    OverflowY,
    OverflowInline,
    OverflowBlock,
    OverflowClipMargin,
    OverflowAnchor,
    Padding,
    PaddingBottom,
    PaddingLeft,
    PaddingRight,
    PaddingTop,
    Margin,
    MarginBottom,
    MarginLeft,
    MarginRight,
    MarginTop,
    Width,
    Height,
    MinWidth,
    MinHeight,
    MaxWidth,
    MaxHeight,
    BoxSizing,
    BoxShadow,
    BoxDecorationBreak,
    Position,
    Top,
    Right,
    Bottom,
    Left,
    ZIndex,
    Float,
    Clear,
    DisplayType,
    Flex,
    FlexBasis,
    FlexDirection,
    FlexFlow,
    FlexGrow,
    FlexShrink,
    FlexWrap,
    Order,
    AlignContent,
    AlignItems,
    AlignSelf,
    JustifyContent,
    JustifyItems,
    JustifySelf,
    PlaceContent,
    PlaceItems,
    PlaceSelf,
    Gap,
    RowGap,
    ColumnGap,
    Grid,
    GridArea,
    GridAutoColumns,
    GridAutoFlow,
    GridAutoRows,
    GridColumn,
    GridColumnEnd,
    GridColumnGap,
    GridColumnStart,
    GridGap,
    GridRow,
    GridRowEnd,
    GridRowGap,
    GridRowStart,
    GridTemplate,
    GridTemplateAreas,
    GridTemplateColumns,
    GridTemplateRows,
    TableLayout,
    CaptionSide,
    EmptyCells,
    ListStyle,
    ListStyleImage,
    ListStylePosition,
    ListStyleType,
    Content,
    CounterIncrement,
    CounterReset,
    CounterSet,
    Quotes,
    Cursor,
    CaretColor,
    Opacity,
    Transform,
    TransformOrigin,
    TransformStyle,
    Translate,
    Rotate,
    Scale,
    Perspective,
    PerspectiveOrigin,
    BackfaceVisibility,
    Filter,
    BackdropFilter,
    Clip,
    ClipPath,
    ClipRule,
    Mask,
    MaskClip,
    MaskComposite,
    MaskImage,
    MaskMode,
    MaskOrigin,
    MaskPosition,
    MaskRepeat,
    MaskSize,
    MaskType,
    SVGWidth,
    SVGHeight,
    SVGX,
    SVGY,
    Fill,
    FillOpacity,
    FillRule,
    Stroke,
    StrokeDasharray,
    StrokeDashoffset,
    StrokeLinecap,
    StrokeLinejoin,
    StrokeMiterlimit,
    StrokeOpacity,
    StrokeWidth,
    VectorEffect,
    Marker,
    MarkerEnd,
    MarkerMid,
    MarkerStart,
    ShapeRendering,
    StopColor,
    StopOpacity,
    ColorInterpolation,
    ColorInterpolationFilters,
    ColorRendering,
    DominantBaseline,
    TextAnchor,
    AlignmentBaseline,
    FloodColor,
    FloodOpacity,
    LightingColor,
    Animation,
    AnimationDelay,
    AnimationDirection,
    AnimationDuration,
    AnimationFillMode,
    AnimationIterationCount,
    AnimationName,
    AnimationPlayState,
    AnimationTimeline,
    AnimationTimingFunction,
    Transition,
    TransitionDelay,
    TransitionDuration,
    TransitionProperty,
    TransitionTimingFunction,
    TimingFunction,
    PageBreakAfter,
    PageBreakBefore,
    PageBreakInside,
    // The three column spellings of the same CSS 2.1 break names. Each is stored under the
    // fragmentation property it aliases and re-spells 'always' as that property's 'column' — a
    // value the modern name takes and 'page-break-*' does not — while its own computed value keeps
    // the word the page wrote (measured, snapshots/_probe_b316_edges.html; see LegacyBreakAlias).
    WebkitColumnBreakAfter,
    WebkitColumnBreakBefore,
    WebkitColumnBreakInside,
    Orphans,
    Widows,
    IMEMode,
    UserSelect,
    PointerEvents,
    Resize,
    ScrollBehavior,
    ScrollMargin,
    ScrollMarginBlock,
    ScrollMarginBlockEnd,
    ScrollMarginBlockStart,
    ScrollMarginBottom,
    ScrollMarginInline,
    ScrollMarginInlineEnd,
    ScrollMarginInlineStart,
    ScrollMarginLeft,
    ScrollMarginRight,
    ScrollMarginTop,
    ScrollPadding,
    ScrollPaddingBlock,
    ScrollPaddingBlockEnd,
    ScrollPaddingBlockStart,
    ScrollPaddingBottom,
    ScrollPaddingInline,
    ScrollPaddingInlineEnd,
    ScrollPaddingInlineStart,
    ScrollPaddingLeft,
    ScrollPaddingRight,
    ScrollPaddingTop,
    ScrollSnapAlign,
    ScrollSnapStop,
    ScrollSnapType,
    OverscrollBehavior,
    OverscrollBehaviorBlock,
    OverscrollBehaviorInline,
    OverscrollBehaviorX,
    OverscrollBehaviorY,
    Container,
    ContainerName,
    ContainerType,
    Contain,
    ContainIntrinsicSize,
    ContainIntrinsicWidth,
    ContainIntrinsicHeight,
    /// <summary>CSS Containment 3 §2.2: the logical pair of the two physical longhands;
    /// they select the axis through the writing mode.</summary>
    ContainIntrinsicInlineSize,
    ContainIntrinsicBlockSize,
    TouchAction,
    ImageRendering,
    ImageOrientation,
    ObjectFit,
    ObjectPosition,
    AspectRatio,
    Isolation,
    MixBlendMode,
    WillChange,
    Appearance,
    AccentColor,
    ColorScheme,
    ForcedColorAdjust,
    PrintColorAdjust,
    Page,
    PageSize,
    BreakAfter,
    BreakBefore,
    BreakInside,
    Columns,
    ColumnCount,
    ColumnFill,
    ColumnRule,
    ColumnRuleColor,
    ColumnRuleStyle,
    ColumnRuleWidth,
    ColumnSpan,
    ColumnWidth,
    RubyAlign,
    RubyPosition,
    RubyMerge,
    MathStyle,
    MathDepth,
    MathShift,
    HangingPunctuation,
    HyphenateCharacter,
    HyphenateLimitChars,
    Hyphens,
    LineBreak,
    InitialLetter,
    InitialLetterAlign,
    InlineSize,
    BlockSize,
    MinInlineSize,
    MinBlockSize,
    MaxInlineSize,
    MaxBlockSize,
    Inset,
    InsetBlock,
    InsetBlockEnd,
    InsetBlockStart,
    InsetInline,
    InsetInlineEnd,
    InsetInlineStart,
    MarginBlock,
    MarginBlockEnd,
    MarginBlockStart,
    MarginInline,
    MarginInlineEnd,
    MarginInlineStart,
    PaddingBlock,
    PaddingBlockEnd,
    PaddingBlockStart,
    PaddingInline,
    PaddingInlineEnd,
    PaddingInlineStart,
    BorderBlock,
    BorderBlockColor,
    BorderBlockEnd,
    BorderBlockEndColor,
    BorderBlockEndStyle,
    BorderBlockEndWidth,
    BorderBlockStart,
    BorderBlockStartColor,
    BorderBlockStartStyle,
    BorderBlockStartWidth,
    BorderBlockStyle,
    BorderBlockWidth,
    BorderInline,
    BorderInlineColor,
    BorderInlineEnd,
    BorderInlineEndColor,
    BorderInlineEndStyle,
    BorderInlineEndWidth,
    BorderInlineStart,
    BorderInlineStartColor,
    BorderInlineStartStyle,
    BorderInlineStartWidth,
    BorderInlineStyle,
    BorderInlineWidth,
    BorderEndEndRadius,
    BorderEndStartRadius,
    BorderStartEndRadius,
    BorderStartStartRadius,
    Size,
    Zoom,
    MaxLines,
    LineClamp,
    WebkitLineClamp,
    TextSecurity,
    Highlight,
    InputSecurity,
    ContentVisibility,
    ContentVisibilityAutoState,
    ScrollbarWidth,
    ScrollbarColor,
    ScrollbarGutter,
    FieldSizing,
    AnchorName,
    /// <summary>'baseline-source' (CSS Inline 3 §3.1). The id exists so the cascade stores the
    /// keyword and 'getComputedStyle' has something to print: measured, the reference engine answers
    /// 'auto' for a box that declares nothing, and 'none' is not a value of this property.</summary>
    BaselineSource,
    PositionAnchor,
    AnchorDefault,
    AnchorScope,
    PositionTryOptions,
    PositionTryOrder,
    PositionTry,
    StartingStyle,
    ViewTransitionName,
    ViewTransitionClass,
    InterpolateSize,
    Offset,
    OffsetPath,
    OffsetDistance,
    OffsetPosition,
    OffsetAnchor,
    OffsetRotate,
    OffsetPositionNormal,
    /// <summary>The `all` shorthand (CSS Properties 4 §all): resets every property
    /// except direction/unicode-bidi to a CSS-wide keyword value.</summary>
    All,
    /// <summary>CSS Text 3 §3.4.</summary>
    TabSize,
    /// <summary>CSS Text 4 §3.2/§4.1/§4.3 — the modular longhands that
    /// 'white-space' and 'text-wrap' are shorthands of.</summary>
    WhiteSpaceCollapse,
    TextWrapMode,
    TextWrapStyle,
    /// <summary>CSS Writing Modes 4 §3.4. The applier has had a case for this since long
    /// before it could ever run: with no ID the cascade dropped every 'unicode-bidi'
    /// declaration — even an inline style — before reaching it.</summary>
    UnicodeBidi,
    /// <summary>CSS Transforms 1 §3: which box a transform's percentages and origin resolve
    /// against. It had no ID, so the cascade dropped every declaration before the applier.</summary>
    TransformBox,
    /// <summary>CSS SVG 2 §12.4 / Painting Order: the order a shape's fill, stroke and markers are
    /// painted in. The reference engine declares it and a page reads it back, so it needs an id even
    /// while this engine still paints every shape in the default order.</summary>
    PaintOrder,
    /// <summary>CSS Text 4 §4.7. This engine has no behaviour for it, but the reference engine
    /// folds <c>-webkit-text-size-adjust</c> onto it, and folding is a lookup by id: without one
    /// the declaration is stored under the prefixed spelling it was written with, which is not
    /// what a reference engine prints for it (snapshots/out/_b257_edge_names.txt).</summary>
    TextSizeAdjust,
    // The seven properties below are the '-webkit-' spellings measured (snapshots/out/
    // _b257_edge_names.txt) to be a property of their own rather than an alias: the reference
    // engine stores the declaration under the prefixed name, prints it back under the prefixed
    // name and reads the unprefixed name as nothing at all — '-webkit-writing-mode: vertical-rl'
    // leaves 'getPropertyValue("writing-mode")' on the same block empty. They share their
    // unprefixed twin's behaviour, which is what <see cref="CssPropertyIdExtensions.BehaviourId"/>
    // is for; the id exists so the declaration has a place to be stored in.
    WebkitBorderImage,
    WebkitBoxDecorationBreak,
    WebkitLineBreak,
    // Three names the reference engine declares, validates and answers a computed value for, and
    // that this engine reads from no layout step: they need ids so the cascade dispatches the
    // declaration at all, and their value set lives in the one table that echoes them
    // (Acrux.Core.Css.Resolver.EchoedProperties). Without an id the CSSOM keeps the text and the
    // computed surface answers the initial — which is two answers to one question (measured:
    // 'baseline-shift: sub' and 'font-variant-emoji: emoji' each read back what was written).
    BaselineShift,
    FontVariantEmoji,
    ViewTransitionGroup,
    WebkitTextOrientation,
    WebkitTextSecurity,
    WebkitWritingMode,
    // The two halves 'border-spacing' expands to. They are not aliases of an unprefixed twin — they
    // are one axis of it each — so they take no <see cref="CssPropertyIdExtensions.BehaviourId"/>
    // entry; they need ids for the reason 'caret-shape' did: a stylesheet writes the shorthand, the
    // cascade expands it into these two names, and without an id the parser answers Invalid and the
    // gaps a table's cells sit at disappear before the declaration reaches the applier (measured: a
    // sheet rule 'border-spacing: 4px 6px' left the cells touching while the same value written
    // through the CSSOM gapped them by 4px and 6px).
    WebkitBorderHorizontalSpacing,
    WebkitBorderVerticalSpacing,
    // 'caret-shape' is read, validated, stored and echoed but never consumed (the platform caret is
    // one shape). It needs an id so the cascade dispatches the declaration to the applier at all —
    // without one FromString answers Invalid and the value is dropped before it can reach the field
    // the computed surface prints (measured: 'caret-shape: bar' computed 'auto' until this existed).
    CaretShape,
    // These four are read, validated, stored and echoed but not consumed: 'speak' belongs to a
    // screen reader this engine has no channel to, and the shape trio is CSS Shapes 1 §4/§11, whose
    // float exclusion the line breaker does not carve out yet. They need ids for the same reason
    // 'caret-shape' did — without one FromString answers Invalid, the cascade drops the declaration
    // before it reaches the applier's echo branch, and the computed surface prints the initial for
    // a value the page clearly wrote (measured: 'shape-outside: circle(50%)' computed 'none' and
    // 'speak: spell-out' computed 'normal').
    Speak,
    ShapeOutside,
    ShapeMargin,
    ShapeImageThreshold,
    // SVG 2 §5.10-§5.12: the geometry a shape's box is drawn from, which CSS reads as a property
    // like any other. A bare number IS a length here (the user unit the attribute took), so these
    // sit outside the rule a CSS length must carry its unit (#307), and none of them inherits: a
    // child of a 'cx: 5' parent computes its own initial (measured, every one of the eight).
    // 'x' and 'y' were declared only for a '@supports' test until now, so their computed surface
    // had no answer at all.
    Cx,
    Cy,
    R,
    Rx,
    Ry,
    X,
    Y,
    // SVG 2 §10.3.3: the path a shape follows, as 'none' or a quoted path string. This engine draws
    // no CSS-specified path yet, but the reference engine reads, echoes and computes the value, so
    // it needs the id the cascade dispatches on.
    D,
    // Two '-webkit-' names the reference engine declares with a value set of their own, and answers
    // a computed value for even when the page wrote nothing: 'logical' is the only spelling
    // '-webkit-rtl-ordering' takes ('numeric' is refused — measured, sup=0 with the initial still
    // printed), and '-webkit-text-combine' is 'none' or 'horizontal'. Both inherit.
    WebkitRtlOrdering,
    WebkitTextCombine,
    // Chrome's own seat: the region of the window a page hands to the window manager. 'drag' and
    // 'no-drag' are the two values and 'none' is a third spelling of 'no-drag' that keeps its own
    // echo (measured); 'auto' — the word the property would need for "no region" — is refused.
    WebkitAppRegion,
    // The names below are declared by the reference engine and read, validated, stored and echoed
    // here, but no layout step consumes them yet (the timeline pair has no scroll or view timeline
    // to name, 'interactivity' has no inert-region behaviour, 'caret-animation' has no caret). They
    // need ids for the same reason 'caret-shape' and the shape trio did: the cascade dispatches by
    // id, so without one the declaration is dropped before it can reach the echoed text the
    // computed surface prints — measured, every name below answered the empty string for both
    // surfaces before this existed.
    TextAutospace,
    TextSpacingTrim,
    TextBoxTrim,
    TextBoxEdge,
    TextBox,
    // CSS Reading Order 1. 'reading-flow' names a grid flow axis; the reference engine reads it
    // and it has to reach the cascade as a declared property, which needs an id here.
    ReadingFlow,
    // CSS View Transitions 2 / Interest Events: the delay before an interest-triggered animation
    // starts. The reference engine reads it and it has to reach the cascade, so it needs an id.
    InterestDelay,
    CaretAnimation,
    Interactivity,
    ScrollInitialTarget,
    AnimationComposition,
    AnimationRange,
    AnimationRangeStart,
    AnimationRangeEnd,
    FontPalette,
    ScrollTimelineAxis,
    ScrollTimelineName,
    TimelineScope,
    ViewTimelineAxis,
    ViewTimelineInset,
    ViewTimelineName,
    PositionTryFallbacks,
    // Declared by the reference engine, read and echoed here, and consumed by nothing yet: the
    // top layer has no dialog to sit in, the anchor-positioning pair has no anchor to place
    // against, and a view or scroll timeline has no scroller to name. They need ids for the same
    // reason the shape trio did — the cascade dispatches by id, and without one a declaration is
    // dropped before it can reach the text the computed surface prints.
    Overlay,
    PositionArea,
    PositionVisibility,
    TransitionBehavior,
    ObjectViewBox,
    ScrollTimeline,
    ViewTimeline,
    // CSS Overflow 5 §3 (the marker-group pseudo-element anchor). The reference engine declares it,
    // reads it, echoes it and inherits nothing from it; this engine has no ::scroll-marker-group box
    // to place, so it lives in the echo table like the shape trio did before it had a consumer.
    ScrollMarkerGroup,
    // CSS Fonts 4 §8.7.4. The reference engine declares it, reads it and echoes it; no text layout
    // step consumes it yet. It needs an id for the same reason the trio above did — the cascade
    // dispatches by id, and without one a declaration is dropped before it can reach the text the
    // computed surface prints (measured: 'font-variant-alternates: historical-forms' echoes AND
    // computes itself, where an unknown name only echoes).
    FontVariantAlternates,
    // CSS Rounding 1 §3, §4. The reference engine declares 'corner-shape' and reads a shape per
    // corner, in the physical and the logical spelling of the same four corners; this engine has no
    // shape consumer in the paint yet, so the nine names live in the echo table — and they need ids
    // for the reason the note above gives: without one a declaration is dropped before it can reach
    // the text the computed surface prints (measured: 'corner-shape: scoop' echoes AND computes
    // 'scoop', where an unknown name only echoes).
    CornerShape,
    CornerTopLeftShape,
    CornerTopRightShape,
    CornerBottomRightShape,
    CornerBottomLeftShape,
    CornerStartStartShape,
    CornerStartEndShape,
    CornerEndStartShape,
    CornerEndEndShape,
    // CSS Animations 2 §6. The reference engine declares 'animation-trigger' and answers 'none'
    // for it even when the page writes an event name, a dashed token or 'auto' — each of those is
    // refused as a value (all measured) — so the property is read, echoed and computed while the
    // trigger itself has nothing here to fire on. It needs an id for the reason the note above
    // gives: without one the computed surface answers nothing at all.
    AnimationTrigger,
    MaxProperties
}

public static class CssPropertyIdExtensions
{
    private static readonly Dictionary<string, CssPropertyId> NameToId = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<CssPropertyId, string> IdToName = new();

    static CssPropertyIdExtensions()
    {
        foreach (CssPropertyId id in Enum.GetValues<CssPropertyId>())
        {
            if (id == CssPropertyId.Invalid || id == CssPropertyId.MaxProperties) continue;
            string name = id.ToString();
            name = System.Text.RegularExpressions.Regex.Replace(name, "([a-z])([A-Z])", "$1-$2").ToLowerInvariant();
            if (name == "i-m-e-mode") name = "ime-mode";
            if (name == "zindex") name = "z-index";
            if (name == "s-v-g-width") name = "svg-width";
            if (name == "s-v-g-height") name = "svg-height";
            if (name == "s-v-g-x") name = "svg-x";
            if (name == "s-v-g-y") name = "svg-y";
            // An id named 'WebkitX' is one of the prefixed-only properties below, and the name it
            // is stored and printed under carries the dash the enum cannot spell.
            if (name.StartsWith("webkit-", StringComparison.Ordinal)) name = "-" + name;
            NameToId[name] = id;
            IdToName[id] = name;
        }

        // Register vendor-prefixed aliases so -webkit-appearance, -moz-* etc.
        // resolve to the same property ID as their unprefixed counterparts.
        foreach (var entry in NameToId.ToArray())
        {
            foreach (var prefix in new[] { "-webkit-", "-moz-", "-ms-", "-o-" })
                NameToId.TryAdd(prefix + entry.Key, entry.Value);
        }

        // The four legacy logical edges, measured to be stored under the logical property they
        // name rather than under either spelling of their own: 'setProperty('-webkit-margin-end',
        // …)' leaves cssText printing 'margin-inline-end: …' (snapshots/out/_b257_edge_names.txt).
        // The one prefixed spelling that is NOT a property: the reference engine drops
        // '-webkit-hyphens: auto' from the declaration block and answers the empty string for its
        // computed value (measured), which is what an unknown name does — while '-webkit-line-break'
        // and '-webkit-text-size-adjust' beside it are both real. The generic loop above cannot know
        // that difference, so the exception is spelled out here.
        NameToId.Remove("-webkit-hyphens");
        NameToId["-webkit-margin-start"] = CssPropertyId.MarginInlineStart;
        NameToId["-webkit-margin-end"] = CssPropertyId.MarginInlineEnd;
        NameToId["-webkit-padding-start"] = CssPropertyId.PaddingInlineStart;
        NameToId["-webkit-padding-end"] = CssPropertyId.PaddingInlineEnd;
    }

    /// <summary>The id whose behaviour a declaration should be run through. The <c>-webkit-</c>
    /// spellings that are properties of their own (see the ids above) share their twin's behaviour
    /// entirely, so only their <i>name</i> is different: every code that decides what a value does
    /// reads the twin, and every code that prints the declaration reads the id as authored.</summary>
    public static CssPropertyId BehaviourId(CssPropertyId id) => id switch
    {
        CssPropertyId.WebkitBorderImage => CssPropertyId.BorderImage,
        CssPropertyId.WebkitBoxDecorationBreak => CssPropertyId.BoxDecorationBreak,
        CssPropertyId.WebkitLineBreak => CssPropertyId.LineBreak,
        CssPropertyId.WebkitLineClamp => CssPropertyId.LineClamp,
        CssPropertyId.WebkitTextOrientation => CssPropertyId.TextOrientation,
        CssPropertyId.WebkitTextSecurity => CssPropertyId.TextSecurity,
        CssPropertyId.WebkitWritingMode => CssPropertyId.WritingMode,
        _ => id,
    };

    /// <summary>The name a value is applied under: the twin of a prefixed-only property, and the
    /// name itself for every other one — including a prefixed name this engine has no id for,
    /// which has no twin to fall back on. See <see cref="BehaviourId"/>.</summary>
    public static string BehaviourName(string name)
    {
        var twin = BehaviourId(FromString(name));
        return twin == FromString(name) ? name : ToString(twin);
    }

    public static CssPropertyId FromString(string name)
    {
        if (NameToId.TryGetValue(name, out var id))
            return id;
        // A script that reaches a prefixed property through its IDL member gets the dash from the
        // member path itself (CssStyleDeclaration.ToCssName turns 'webkitLineClamp' into
        // '-webkit-line-clamp'), and NOT from here: measured, setProperty('webkit-line-clamp', …)
        // is refused, so a name without the leading dash is not a property this engine knows.
        return CssPropertyId.Invalid;
    }

    /// <summary>Whether a name is a custom property, which is a prefix test and not a lookup: the
    /// reference engine accepts one whatever follows the two dashes. A declaration stored under a
    /// name this engine has no id for sits in the same map but is not one, and must not be read as
    /// a place for <c>var()</c> to look things up in.</summary>
    public static bool IsCustomPropertyName(string name) =>
        name.StartsWith("--", StringComparison.Ordinal);

    public static string ToString(CssPropertyId id)
    {
        if (IdToName.TryGetValue(id, out var name))
            return name;
        return id.ToString();
    }

    /// <summary>The name a declaration is stored and printed under. Measured over the 105
    /// <c>-webkit-</c> spellings the reference engine accepts
    /// (snapshots/out/_b257_edge_names.txt), a prefix does three different things: 72 of them are
    /// aliases of an existing property and are stored under the unprefixed name, so
    /// <c>style.setProperty('-webkit-appearance', 'none')</c> leaves <c>'appearance'</c> reading back
    /// 'none' and <c>cssText</c> printing 'appearance: none;'; 29 of them are a property of their
    /// own, stored and printed under the prefixed name with the unprefixed name reading back empty
    /// (<c>'-webkit-text-security'</c>, and the legacy box model's <c>'-webkit-box-flex'</c>); and
    /// four of them rename to a logical property, which is what <c>'-webkit-margin-end'</c> is
    /// stored as. A name this engine has no id for is somebody else's property and keeps its own
    /// spelling, and a custom property is never an alias of anything.</summary>
    public static string CanonicalName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.StartsWith("--", StringComparison.Ordinal)) return name;
        // The IDL spelling of a prefixed property is turned back into the CSS name where the member
        // is read (CssStyleDeclaration.ToCssName, DocumentHost.Hyphenate), NOT here: the same
        // spelling written into setProperty is a name no page can set (measured:
        // 'setProperty("webkit-line-clamp", "none")' is refused while 'style.webkitLineClamp' is
        // stored under '-webkit-line-clamp').
        var id = FromString(name);
        return id == CssPropertyId.Invalid || id == CssPropertyId.Variable ? name : ToString(id);
    }
}