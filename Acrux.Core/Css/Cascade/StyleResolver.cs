using Acrux.Core.Css.ElementStyles;
using Acrux.Core.Css.Matcher;
using Acrux.Core.Css.Properties;
using Acrux.Core.Css.Resolver;
using Acrux.Core.Css.Rules;
using Acrux.Core.Css.Tokenizer;
using Acrux.Core.Css.Values;
using Acrux.Core.Dom;

namespace Acrux.Core.Css.Cascade;

/// <summary>
/// Resolves ComputedStyle for elements based on the document's stylesheets.
/// Mirrors Blink's StyleResolver: collects matching rules, applies the cascade,
/// then adjusts the resulting style.
/// </summary>
public class StyleResolver
{
    private readonly List<StyleSheetContents> _authorSheets = new();
    private StyleSheetContents? _uaSheet;
    private readonly SelectorChecker _checker = new();
    private readonly StyleAdjuster _adjuster = new();
    private int _treeOrderCounter;
    private float _viewportWidth = 1024;
    private float _viewportHeight = 768;
    /// <summary>The root element's computed font size, recorded while the document is walked. A
    /// 'rem' written by any element at any depth is a share of this number, so every style the walk
    /// produces carries it (CSS Values 4 §6.3).</summary>
    private float _rootFontSize = 16;
    /// <summary>The element the document walk started at. Its settled font size is the one every
    /// 'rem' in the document is a share of, so the walk has to know which element it was.</summary>
    private Element? _rootElement;
    private string _colorScheme = "light";
    /// <summary>The one environment every '@media' condition in this resolve is asked against.
    /// It is rebuilt by <see cref="SetViewport"/> rather than read per rule, so a rule and
    /// 'window.matchMedia' cannot drift apart mid-document, and so that the device scale the page
    /// is being rasterised at reaches 'resolution' (CSS Media Queries 4 §7.9).</summary>
    private MediaQueryEnvironment _mediaEnv = MediaQueryEnvironment.Default(1024, 768, "light");
    /// <summary>Each cascade layer name mapped to its ordering index, registered on first mention
    /// across every author stylesheet of this resolve (CSS Cascade Layers 5 §6.1). The unlayered
    /// rules sit in a layer after every named one, so they win over any layered rule of the same
    /// origin and importance.</summary>
    private readonly Dictionary<string, int> _layerOrder = new(StringComparer.Ordinal);
    private int _layerCounter;

    /// <summary>The layer index the unlayered author rules sit in: beyond every named layer, so an
    /// unlayered rule beats a layered one regardless of source order (CSS Cascade Layers 5 §1).</summary>
    private const int UnlayeredLayerOrder = int.MaxValue - 1;

    private sealed class CandidateRule
    {
        public required StyleRule Rule;
        public required CssSelector Selector;
        public required int Position;
        public required int Order;
        public required CascadeOrigin Origin;
        public required int LayerOrder;
        public required int TreeOrder;
        public List<StyleRuleContainer>? Containers;
    }

    private sealed class RuleIndex
    {
        public readonly List<CandidateRule> Universal = new();
        public readonly Dictionary<string, List<CandidateRule>> Ids = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, List<CandidateRule>> Classes = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, List<CandidateRule>> Tags = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly RuleIndex _uaRules = new();
    private readonly RuleIndex _authorRules = new();
    private readonly List<CandidateRule> _candidateScratch = new();
    private readonly Dictionary<CssPropertyValueSet, (int Version, CssPropertyValueSet Expanded)> _expansionCache = new();
    private readonly Dictionary<string, CssPropertyValueSet> _uaFallbackCache = new();
    private readonly Dictionary<string, CssPropertyValueSet> _inlineParseCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CssPropertyValueSet> _jsModifiedParseCache = new(StringComparer.Ordinal);
    private int _indexOrder;
    private bool _indexReady;

    public StyleResolver(StyleSheetContents? authorSheet = null, StyleSheetContents? uaSheet = null)
    {
        if (authorSheet != null) _authorSheets.Add(authorSheet);
        _uaSheet = uaSheet;
    }

    /// <summary>Adds an author stylesheet (parsed via the Prism token pipeline).</summary>
    public void AddStyleSheet(StyleSheetContents sheet)
    {
        if (sheet != null) _authorSheets.Add(sheet);
        _indexReady = false;
    }

    public void AddStyleSheets(IEnumerable<StyleSheetContents> sheets)
    {
        foreach (var s in sheets)
            if (s != null) _authorSheets.Add(s);
        _indexReady = false;
    }

    public void ConfigureSheets(StyleSheetContents? uaSheet, IEnumerable<StyleSheetContents> authorSheets)
    {
        _uaSheet = uaSheet;
        _authorSheets.Clear();
        _authorSheets.AddRange(authorSheets);
        _indexReady = false;
    }

    public void SetViewport(float width, float height, string colorScheme = "light", float resolutionDppx = 1f)
    {
        _viewportWidth = width;
        _viewportHeight = height;
        _colorScheme = colorScheme;
        _mediaEnv = MediaQueryEnvironment.Default(width, height, colorScheme, resolutionDppx);
        _indexReady = false;
    }

    /// <summary>
    /// Resolve the computed style for a single element, given its parent's computed style.
    /// </summary>
    public ComputedStyle? ResolveStyle(Element element, ComputedStyle? parentStyle)
    {
        if (!_indexReady) BuildRuleIndex();
        var style = new ComputedStyle();
        // The viewport belongs to the style, not to the property: a computed value that has to
        // print a 'vh' as pixels needs the number the cascade was given, and it is the same
        // number the layout will use.
        style.ComputedViewportWidth = _viewportWidth;
        style.ComputedViewportHeight = _viewportHeight;
        // The root's font belongs to the style from its first moment: a 'rem' the cascade prices
        // while it runs reads it off the ambient style, and a style that has not been told yet makes
        // every expression fall back to the font of the element that wrote it (CSS Values 4 §6.3).
        style.RootFontSize = _rootFontSize;
        if (parentStyle != null)
            InheritProperties(style, parentStyle);

        var state = new CascadeResolverState
        {
            Element = element,
            ParentStyle = parentStyle,
            ViewportWidth = _viewportWidth,
            ViewportHeight = _viewportHeight,
            RootFontSize = _rootFontSize,
            ColorScheme = _colorScheme,
        };
        element.ComputedStyle = style;

        var cascade = new StyleCascade(state);

        // 1. UA styles (parsed UA stylesheet at UserAgent origin, then registry fallback)
        MatchUAStyles(element, state);

        // 2. Presentational hints (HTML width/height/border/cellspacing attributes)
        MatchPresentationalHints(element, state);

        // 3. Author styles
        MatchAuthorStyles(element, state);

        // 4. Inline style
        MatchInlineStyle(element, state);

        // 5. JS-modified styles (element.style assignments) - highest origin
        MatchJsModifiedStyle(element, state);

        // 6. Apply the cascade
        cascade.Apply();

        // 7. Adjust the computed style
        // @keyframes are NOT folded in here: the cascade must yield the
        // element's *underlying* value so the animation engine has a clean base to
        // sample over, and so a transition's after-change style is the declared
        // value rather than an animated one.
        _adjuster.AdjustComputedStyle(style, element, parentStyle);

        // The root's font is the number every 'rem' in the document is a share of, and it is only
        // known once the root's own style has settled: the walk starts at the element ResolveDocument
        // was given, so that one — not 'the element with no parent', which is the body on a page
        // whose document element was never reached — fixes it for every element after it.
        if (ReferenceEquals(element, _rootElement)) _rootFontSize = style.FontSize;
        style.RootFontSize = _rootFontSize;
        // A computed length is absolute (CSS Values 3 §7), and the layout reads the style on that
        // assumption: a box field still holding an 'em' or a 'rem' is a box field it does not see.
        style.ResolveDefiniteLengths();

        return style;
    }

    private void BuildRuleIndex()
    {
        _uaRules.Universal.Clear();
        _uaRules.Ids.Clear();
        _uaRules.Classes.Clear();
        _uaRules.Tags.Clear();
        _authorRules.Universal.Clear();
        _authorRules.Ids.Clear();
        _authorRules.Classes.Clear();
        _authorRules.Tags.Clear();
        _indexOrder = 0;
        _layerOrder.Clear();
        _layerCounter = 0;

        if (_uaSheet != null)
        {
            int position = 0;
            IndexRules(_uaSheet.ChildRules, _uaRules, CascadeOrigin.UserAgent, 0, 0, ref position, null);
        }
        foreach (var sheet in _authorSheets)
        {
            int treeOrder = _treeOrderCounter++;
            if (!MediaQueryEvaluator.Evaluate(sheet.MediaText, _viewportWidth, _viewportHeight, _colorScheme, _mediaEnv))
                continue;
            int position = 0;
            IndexRules(sheet.ChildRules, _authorRules, CascadeOrigin.Author, UnlayeredLayerOrder, treeOrder, ref position, null);
        }
        _treeOrderCounter = 0;
        _indexReady = true;
    }

    private void IndexRules(List<StyleRuleBase> rules, RuleIndex index, CascadeOrigin origin,
        int layerOrder, int treeOrder, ref int position, List<StyleRuleContainer>? containers)
    {
        foreach (var rule in rules)
        {
            if (rule is StyleRule styleRule)
            {
                int rulePosition = position++;
                int ruleOrder = _indexOrder++;
                foreach (var selector in styleRule.Selectors)
                {
                    selector.ComputeSpecificity();
                    var candidate = new CandidateRule
                    {
                        Rule = styleRule,
                        Selector = selector,
                        Position = rulePosition,
                        Order = ruleOrder,
                        Origin = origin,
                        LayerOrder = layerOrder,
                        TreeOrder = treeOrder,
                        Containers = containers,
                    };
                    AddCandidate(index, candidate);
                }
            }
            else if (rule is StyleRuleMedia media)
            {
                if (MediaQueryEvaluator.Evaluate(media.ConditionText, _viewportWidth, _viewportHeight, _colorScheme, _mediaEnv))
                    IndexRules(media.ChildRules, index, origin, layerOrder, treeOrder, ref position, containers);
            }
            else if (rule is StyleRuleSupports supports)
            {
                if (CssPropertyApplier.EvaluateSupportsCondition(supports.ConditionText))
                    IndexRules(supports.ChildRules, index, origin, layerOrder, treeOrder, ref position, containers);
            }
            else if (rule is StyleRuleContainer container)
            {
                var nested = containers == null ? new List<StyleRuleContainer>() : new List<StyleRuleContainer>(containers);
                nested.Add(container);
                IndexRules(container.ChildRules, index, origin, layerOrder, treeOrder, ref position, nested);
            }
            else if (rule is StyleRuleLayerBlock layerBlock)
            {
                // A cascade layer block indexes its rules into the layer it names, which is
                // registered on first mention so a layer named later sorts after one named
                // earlier (CSS Cascade Layers 5 §1, §6.1).
                int nestedLayerOrder = LayerOrderOf(layerBlock);
                IndexRules(layerBlock.ChildRules, index, origin, nestedLayerOrder, treeOrder, ref position, containers);
            }
            else if (rule is StyleRuleGroup group)
            {
                IndexRules(group.ChildRules, index, origin, layerOrder, treeOrder, ref position, containers);
            }
        }
    }

    /// <summary>The ordering index of a cascade layer, registering it on first mention so a layer
    /// named later sorts after one named earlier (CSS Cascade Layers 5 §1, §6.1). The name is the
    /// layer's dotted path, so 'a' and 'a.b' are distinct layers.</summary>
    private int LayerOrderOf(StyleRuleLayerBlock layerBlock)
    {
        var name = layerBlock.LayerName.Count > 0 ? string.Join(".", layerBlock.LayerName) : "";
        if (_layerOrder.TryGetValue(name, out var order)) return order;
        order = _layerCounter++;
        _layerOrder[name] = order;
        return order;
    }

    private static void AddCandidate(RuleIndex index, CandidateRule candidate)
    {
        CssSelector? tail = candidate.Selector;
        string? id = null;
        string? className = null;
        string? tag = null;
        while (tail != null)
        {
            if (tail.MatchType == CssSelectorMatchType.Id && tail.Value != null)
                id ??= tail.Value;
            else if (tail.MatchType == CssSelectorMatchType.Class && tail.Value != null)
                className ??= tail.Value;
            else if (tail.MatchType == CssSelectorMatchType.Tag && tail.TagName is not null and not "*")
                tag ??= tail.TagName;

            if (tail.Relation != CssSelectorRelation.SubSelector) break;
            tail = tail.Next;
        }

        List<CandidateRule> bucket;
        if (id != null)
        {
            if (!index.Ids.TryGetValue(id, out bucket!)) index.Ids[id] = bucket = new();
        }
        else if (className != null)
        {
            if (!index.Classes.TryGetValue(className, out bucket!)) index.Classes[className] = bucket = new();
        }
        else if (tag != null)
        {
            if (!index.Tags.TryGetValue(tag, out bucket!)) index.Tags[tag] = bucket = new();
        }
        else
        {
            bucket = index.Universal;
        }
        bucket.Add(candidate);
    }

    private void MatchIndexedRules(Element element, CascadeResolverState state, RuleIndex index)
    {
        _treeOrderCounter++;
        _candidateScratch.Clear();
        if (element.Id != null && index.Ids.TryGetValue(element.Id, out var idRules))
            _candidateScratch.AddRange(idRules);
        foreach (var className in element.ClassList)
            if (index.Classes.TryGetValue(className, out var classRules))
                _candidateScratch.AddRange(classRules);
        if (index.Tags.TryGetValue(element.TagName, out var tagRules))
            _candidateScratch.AddRange(tagRules);
        _candidateScratch.Sort(static (a, b) => a.Order.CompareTo(b.Order));

        int si = 0, ui = 0;
        while (si < _candidateScratch.Count || ui < index.Universal.Count)
        {
            CandidateRule candidate;
            if (ui >= index.Universal.Count || (si < _candidateScratch.Count && _candidateScratch[si].Order <= index.Universal[ui].Order))
                candidate = _candidateScratch[si++];
            else
                candidate = index.Universal[ui++];

            if (candidate.Containers != null)
            {
                bool allowed = true;
                foreach (var container in candidate.Containers)
                    if (!EvaluateContainerConditionText(container.ConditionText, element)) { allowed = false; break; }
                if (!allowed) continue;
            }
            int ignoredPosition = candidate.Position;
            MatchStyleRule(candidate.Rule, candidate.Selector, element, state, candidate.Origin, candidate.LayerOrder,
                candidate.TreeOrder, ref ignoredPosition);
        }
    }

    public void ResolveDocument(Document document)
    {
        BuildRuleIndex();
        _treeOrderCounter = 0;
        var root = document.DocumentElement ?? document.Body;
        if (root == null) return;

        // The root element inherits from a base User-Agent style: the UA
        // defaults registry (sans-serif, line-height:normal, zero margins...)
        // applied on top of a fresh ComputedStyle. This mirrors the UA sheet's
        // :root defaults without needing an html rule to match.
        var rootStyle = new ComputedStyle();
        ElementStyleRegistry.ApplyUserAgentStyle(rootStyle, root.TagName, root);
        rootStyle.FontSize = 16;
        // Every 'rem' in the document is a share of this number, whatever font the element that
        // wrote it ends up with (CSS Values 4 §6.3).
        _rootElement = root;
        _rootFontSize = rootStyle.FontSize;
        rootStyle.RootFontSize = _rootFontSize;

        ResolveTree(root, rootStyle);
    }

    private void ResolveTree(Element element, ComputedStyle? parent)
    {
        // A generated box (::before / ::after / a floated ::first-letter) has no selector that
        // can match it: its style was built when the box was created, from the originating
        // element's clone plus the pseudo-element's own declarations. Re-resolving it here would
        // find no rule at all and quietly replace that style with plain inheritance, which
        // drops every declaration except the inherited ones (font-size, position, background).
        // Container-query units (cqw/cqi/…) read the nearest container's size, not the viewport
        // (CSS Containment 3 §8). This element's own declarations resolve against the container
        // its ancestors establish, so the scope wraps its own style resolution; a container the
        // element itself establishes applies to its descendants below.
        using var _containerScope = ContainerUnitContext.Use(NearestContainerSize(element));
        var style = element.IsGeneratedPseudoElement && element.ComputedStyle != null
            ? element.ComputedStyle
            : ResolveStyle(element, parent);
        foreach (var child in element.Children)
        {
            if (child is Element childEl)
                ResolveTree(childEl, style);
        }
    }

    /// <summary>The inline/block size of the nearest ancestor that establishes a size container,
    /// which container-query units resolve against (CSS Containment 3 §8). Returns null when no
    /// ancestor is a container, so the units fall back to the viewport. An 'inline-size' container
    /// exposes its inline size and no block size; a 'size' container exposes both.</summary>
    private static ContainerUnitContext.Size? NearestContainerSize(Element element)
    {
        for (var a = element.ParentElement; a != null; a = a.ParentElement)
        {
            var type = a.ComputedStyle?.GetEchoed("container-type");
            if (type is null || type.Equals("normal", StringComparison.OrdinalIgnoreCase)) continue;

            var box = a.LayoutBox;
            float inline, block;
            if (box != null)
            {
                inline = box.ContentBox.Width;
                block = box.ContentBox.Height;
            }
            else if (DefiniteContainerSize(a.ComputedStyle!, type!, out var w, out var h))
            {
                inline = w;
                block = h;
            }
            else
            {
                continue;
            }
            // An 'inline-size' container only guarantees its inline size: a cqh/cqb against it
            // falls back to the block size of last resort by publishing no block size.
            return type.Equals("size", StringComparison.OrdinalIgnoreCase)
                ? new ContainerUnitContext.Size(inline, block)
                : new ContainerUnitContext.Size(inline, 0);
        }
        return null;
    }

    private void MatchUAStyles(Element element, CascadeResolverState state)
    {
        // Parsed UA stylesheet (ua-stylesheet.css) at UserAgent origin.
        if (_uaSheet != null)
            MatchIndexedRules(element, state, _uaRules);

        // Registry fallback for elements not covered by the UA stylesheet.
        string fallbackKey = element.TagName;
        if (element.TagName.Equals("INPUT", StringComparison.OrdinalIgnoreCase))
            fallbackKey += "|" + (element.GetAttribute("type") ?? "text");
        else if (element.TagName.Equals("SELECT", StringComparison.OrdinalIgnoreCase))
            fallbackKey += "|" + element.HasAttribute("multiple") + "|" + element.GetAttribute("size");
        if (!_uaFallbackCache.TryGetValue(fallbackKey, out var fallback))
        {
            var uaStyle = new ComputedStyle();
            ElementStyleRegistry.ApplyUserAgentStyle(uaStyle, element.TagName, element);
            fallback = new CssPropertyValueSet(CssParserMode.UACSS);
            CollectNonDefaultProperties(uaStyle, fallback);
            if (!fallback.HasProperty(CssPropertyId.Display))
                fallback.SetProperty(CssPropertyId.Display, CssIdentifierValue.Create(DisplayToId(uaStyle.Display)));
            _uaFallbackCache[fallbackKey] = fallback;
        }

        if (fallback.PropertyCount > 0)
        {
            state.MatchedRules.Add(new MatchedRuleEntry
            {
                Properties = ExpandShorthands(fallback),
                Priority = new CascadePriority(CascadeOrigin.UserAgent, 0, _treeOrderCounter++, 0, false)
            });
        }
    }

    private void MatchPresentationalHints(Element element, CascadeResolverState state)
    {
        // A presentational hint carries attribute-level specificity (0,1,0), matching how the
        // reference engine ranks the width/height attributes: they must beat the UA stylesheet's
        // element selectors (0,0,1 — 'object{width:300px}'), or an <object width=180> would
        // measure 300 instead of 180. Being in the UA origin, any author rule still overrides it.
        var priority = new CascadePriority(CascadeOrigin.UserAgent, 0, _treeOrderCounter++, 0, false,
            specificityB: 1);
        string tag = element.TagName;
        var props = new CssPropertyValueSet();

        if (tag is "VIDEO" or "IFRAME" or "EMBED" or "OBJECT" or "IMG")
        {
            if (uint.TryParse(element.GetAttribute("width"), out uint w) && w > 0)
                SetPx(props, "width", w);
            if (uint.TryParse(element.GetAttribute("height"), out uint h) && h > 0)
                SetPx(props, "height", h);
        }

        // <ol type="1|A|a|I|i"> is a presentational hint that maps to
        // list-style-type. The UA stylesheet carries 'ol{list-style-type:decimal}'
        // at element specificity (0,0,1), so this hint is given (0,1,0) to beat it
        // while staying in the UA origin — any author rule (higher origin) still
        // overrides it, matching how browsers treat the type attribute.
        if (tag == "OL")
        {
            var listType = element.GetAttribute("type") switch
            {
                "A" => CssValueId.UpperAlpha,
                "a" => CssValueId.LowerAlpha,
                "I" => CssValueId.UpperRoman,
                "i" => CssValueId.LowerRoman,
                "1" => CssValueId.Decimal,
                _ => CssValueId.Invalid,
            };
            if (listType != CssValueId.Invalid)
            {
                var typeProps = new CssPropertyValueSet();
                typeProps.SetProperty(CssPropertyId.ListStyleType, CssIdentifierValue.Create(listType));
                state.MatchedRules.Add(new MatchedRuleEntry
                {
                    Properties = typeProps,
                    Priority = new CascadePriority(CascadeOrigin.UserAgent, 0, _treeOrderCounter++, 0, false, 0, 0, 1, 0)
                });
            }
        }

        if (tag == "TABLE")
        {
            if (int.TryParse(element.GetAttribute("border"), out int b) && b > 0)
                ApplyBorderHints(props, b);
            if (int.TryParse(element.GetAttribute("cellspacing"), out int cs))
                props.SetProperty(CssPropertyId.BorderSpacing, CssNumericLiteralValue.Create(cs, CssUnitType.Pixels));
            // HTML §10.3.3.2.2: a table's width attribute is a used-width hint and
            // its height attribute a minimum-height hint.
            if (PresentationalLength(element, "width") is { } tableWidth)
                props.SetProperty(CssPropertyId.Width, tableWidth);
            if (PresentationalLength(element, "height") is { } tableHeight)
                props.SetProperty(CssPropertyId.MinHeight, tableHeight);
        }

        // Cells, rows and column groups carry the same width hint; a cell's height
        // attribute is its height, a row's the minimum height of the row.
        if (tag is "TD" or "TH" or "TR" or "COL" or "COLGROUP")
        {
            if (PresentationalLength(element, "width") is { } cellWidth)
                props.SetProperty(CssPropertyId.Width, cellWidth);
            if (PresentationalLength(element, "height") is { } cellHeight)
                props.SetProperty(tag == "TR" ? CssPropertyId.MinHeight : CssPropertyId.Height, cellHeight);
        }

        if (tag is "TD" or "TH")
        {
            var tableParent = element.ParentElement;
            while (tableParent != null && tableParent.TagName.ToUpperInvariant() != "TABLE")
                tableParent = tableParent.ParentElement;
            if (tableParent != null)
            {
                if (int.TryParse(tableParent.GetAttribute("cellpadding"), out int cp) && cp >= 0)
                    props.SetProperty(CssPropertyId.PaddingTop, CssNumericLiteralValue.Create(cp, CssUnitType.Pixels));
                if (int.TryParse(tableParent.GetAttribute("border"), out int b) && b > 0)
                    ApplyBorderHints(props, b);
            }
        }

        if (props.PropertyCount > 0)
        {
            state.MatchedRules.Add(new MatchedRuleEntry { Properties = props, Priority = priority });
        }

        // SVG presentation attributes are CSS declarations in their own right (SVG 2 §6.4):
        // 'fill="red"' is 'fill: red' at UA-origin presentational-hint priority, so it sets the
        // computed value a script reads and loses to any author rule. This engine has no SVG
        // geometry/paint layout, but the computed surface still has to answer them — a CSS rule
        // or setProperty('fill',…) already reaches it, and the attribute was the one channel that
        // did not (measured: fill="red" computed black). Parsing the attributes through the same
        // declaration-block parser the style attribute uses keeps the value reading identical.
        if (element.NamespaceUri == "http://www.w3.org/2000/svg")
        {
            var svgProps = new CssPropertyValueSet();
            foreach (var attr in element.Attributes)
            {
                var name = attr.Key;
                var value = attr.Value;
                if (EchoedProperties.Find(name) == null) continue;
                var block = CssParserImpl.ParseDeclarationBlock(
                    $"{name}:{value}", CssParserContext.Default());
                foreach (var p in block.Properties)
                    svgProps.SetLonghandProperty(p);
            }
            if (svgProps.PropertyCount > 0)
            {
                state.MatchedRules.Add(new MatchedRuleEntry { Properties = svgProps, Priority = priority });
            }
        }
    }

    /// <summary>HTML presentational width/height attributes are a non-negative
    /// number, optionally suffixed with '%' (HTML §10.3.3.2.2). Anything else is
    /// ignored, exactly as the UA style rules do.</summary>
    private static CssNumericLiteralValue? PresentationalLength(Element element, string attribute)
    {
        var raw = element.GetAttribute(attribute)?.Trim();
        if (string.IsNullOrEmpty(raw)) return null;
        bool isPercent = raw.EndsWith('%');
        var number = isPercent ? raw[..^1] : raw;
        if (!float.TryParse(number.Trim(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var value) || value < 0)
            return null;
        return CssNumericLiteralValue.Create(value,
            isPercent ? CssUnitType.Percentage : CssUnitType.Pixels);
    }

    private static void SetPx(CssPropertyValueSet props, string name, float value)
    {
        var id = CssPropertyIdExtensions.FromString(name);
        if (id != CssPropertyId.Invalid)
            props.SetProperty(id, CssNumericLiteralValue.Create(value, CssUnitType.Pixels));
    }

    private static void ApplyBorderHints(CssPropertyValueSet props, int b)
    {
        props.SetProperty(CssPropertyId.BorderTopWidth, CssNumericLiteralValue.Create(b, CssUnitType.Pixels));
        props.SetProperty(CssPropertyId.BorderRightWidth, CssNumericLiteralValue.Create(b, CssUnitType.Pixels));
        props.SetProperty(CssPropertyId.BorderBottomWidth, CssNumericLiteralValue.Create(b, CssUnitType.Pixels));
        props.SetProperty(CssPropertyId.BorderLeftWidth, CssNumericLiteralValue.Create(b, CssUnitType.Pixels));
        props.SetProperty(CssPropertyId.BorderTopStyle, CssIdentifierValue.Create(CssValueId.Solid));
        props.SetProperty(CssPropertyId.BorderRightStyle, CssIdentifierValue.Create(CssValueId.Solid));
        props.SetProperty(CssPropertyId.BorderBottomStyle, CssIdentifierValue.Create(CssValueId.Solid));
        props.SetProperty(CssPropertyId.BorderLeftStyle, CssIdentifierValue.Create(CssValueId.Solid));
        props.SetProperty(CssPropertyId.BorderTopColor, new CssColorValue(SkiaSharp.SKColors.Black));
        props.SetProperty(CssPropertyId.BorderRightColor, new CssColorValue(SkiaSharp.SKColors.Black));
        props.SetProperty(CssPropertyId.BorderBottomColor, new CssColorValue(SkiaSharp.SKColors.Black));
        props.SetProperty(CssPropertyId.BorderLeftColor, new CssColorValue(SkiaSharp.SKColors.Black));
    }

    private void MatchJsModifiedStyle(Element element, CascadeResolverState state)
    {
        // The map is a mirror of the 'style' attribute, so a block the page replaced must be
        // mirrored before this reads it — otherwise a property the new block does not declare keeps
        // the value the block a script wrote had (see <see cref="InlineStyleBlock"/>).
        InlineStyleBlock.SyncWithAttribute(element);
        if (element.Style == null || element.Style.Count == 0) return;
        var styleKey = new System.Text.StringBuilder(element.StyleMirrorText);
        foreach (var kv in element.Style)
            styleKey.Append('\u0001').Append(kv.Key).Append('\u0002').Append(kv.Value);
        string cacheKey = styleKey.ToString();
        if (_jsModifiedParseCache.TryGetValue(cacheKey, out var cachedProps))
        {
            state.MatchedRules.Add(new MatchedRuleEntry
            {
                Properties = cachedProps,
                Priority = new CascadePriority(CascadeOrigin.JsModified, 0, _treeOrderCounter++, 0, false)
            });
            return;
        }
        var props = new CssPropertyValueSet();
        foreach (var kv in element.Style)
        {
            if (string.IsNullOrEmpty(kv.Key) || string.IsNullOrEmpty(kv.Value)) continue;
            var id = kv.Key.StartsWith("--") || kv.Key.Contains('-')
                ? CssPropertyIdExtensions.FromString(kv.Key.Replace("--", "x-"))
                : CssPropertyIdExtensions.FromString(kv.Key);
            if (id != CssPropertyId.Invalid)
            {
                props.SetProperty(id, new CssIdentifierValue(CssValueId.Inherit));
                // Reparse the JS value through the shared applier by carrying the raw
                // text via a CssStringValue-equivalent; reuse the tokenizer.
                var block = CssParserImpl.ParseDeclarationBlock($"{kv.Key}: {kv.Value}", CssParserContext.Default());
                foreach (var p in block.Properties)
                    props.SetProperty((CssPropertyId)p.Name.Id, p.Value);
            }
            else
            {
                var block = CssParserImpl.ParseDeclarationBlock($"{kv.Key}: {kv.Value}", CssParserContext.Default());
                foreach (var p in block.Properties)
                    props.SetLonghandProperty(p);
            }
        }
        if (_jsModifiedParseCache.Count < 4096)
            _jsModifiedParseCache[cacheKey] = props;
        if (props.PropertyCount > 0)
        {
            state.MatchedRules.Add(new MatchedRuleEntry
            {
                Properties = props,
                Priority = new CascadePriority(CascadeOrigin.JsModified, 0, _treeOrderCounter++, 0, false)
            });
        }
    }

    private void MatchAuthorStyles(Element element, CascadeResolverState state)
    {
        MatchIndexedRules(element, state, _authorRules);
    }

    /// <summary>Whether a container query prelude's size/style condition matches, resolved against
    /// the viewport. A container query prelude is '[ <container-name> ] <container-condition>' (CSS
    /// Containment 3 §4): the words before the first parenthesis name the container the query
    /// resolves against, and only what follows is the condition. Until named containers expose
    /// their own size, resolve that condition against the viewport — which is what the reference
    /// does for a page with no narrower ancestor container. The name has to be stripped first:
    /// 'card (min-width: 200px)' is not itself a media query and would answer no for every named
    /// query (measured: the rules applied nothing until the name was stripped).</summary>
    private bool EvaluateContainerConditionText(string condition, Element element)
    {
        if (string.IsNullOrWhiteSpace(condition)) return true;
        var cond = condition.TrimStart();

        // A prelude is '[ <container-name> ] <container-condition>': the words before the first
        // '(' name the container the query resolves against, and the parenthesis starts the
        // condition itself. An unnamed query is already a parenthesis, so its name is empty.
        string name;
        var paren = cond.IndexOf('(');
        if (paren > 0)
        {
            name = cond[..paren].Trim().ToLowerInvariant();
            cond = cond[paren..].TrimStart();
        }
        else
        {
            name = "";
        }

        // A container query resolves against the nearest ancestor that establishes a container of
        // the queried name (CSS Containment 3 §4), not the viewport. Resolving against the
        // viewport instead made 'orientation: landscape' and 'width > 100px' wrongly match a
        // 300px-wide container (measured). With no such ancestor the query matches nothing.
        for (var a = element.ParentElement; a != null; a = a.ParentElement)
        {
            var cs = a.ComputedStyle;
            var type = cs?.GetEchoed("container-type");
            if (type is null || type.Equals("normal", StringComparison.OrdinalIgnoreCase)) continue;

            // A named query only resolves against an ancestor declaring that name; an unnamed one
            // against any container.
            var declName = (cs!.GetEchoed("container-name") ?? "none").ToLowerInvariant();
            if (name.Length > 0 && declName != name) continue;

            var box = a.LayoutBox;
            float w, h;
            if (box != null)
            {
                w = box.ContentBox.Width;
                h = box.ContentBox.Height;
            }
            else
            {
                // The first cascade pass runs before layout, so no box exists yet — but the
                // page reads a container query's effect through getComputedStyle before the
                // later style→layout→re-style pass fixes it, so the query answered nothing
                // there (measured: '@container (min-width:50px)' under an 'inline-size' div
                // of 'width:100px' left its child at the initial). Chromium resolves a
                // container whose size is definite from its computed size without waiting
                // for layout (CSS Containment 3 §3.2), so fall back to that: an absolute
                // width (border-box sizing folds its padding and border in, content-box
                // does not) stands in for the content-box width. With no definite size the
                // query still matches nothing, as it must for a size-unknown container.
                if (!DefiniteContainerSize(cs!, type!, out w, out h)) continue;
            }

            // An 'inline-size' container only exposes its inline size: a query about the block
            // size matches nothing against it (CSS Containment 3 §3.2). 'orientation' compares
            // width against height, and 'aspect-ratio' is a width/height quotient — both read the
            // block size the inline-size container does not expose (measured: neither matches an
            // inline-size container, while both match a 'size' container).
            var isInlineSize = type.Equals("inline-size", StringComparison.OrdinalIgnoreCase);
            if (isInlineSize && QueriesBlockSize(cond))
                return false;
            var env = MediaQueryEnvironment.Default(w, h, _colorScheme);
            return MediaQueryEvaluator.Evaluate(cond, w, h, _colorScheme, env);
        }
        return false;
    }

    /// <summary>Whether a container with no layout box yet has a definite content-box size its
    /// queries can resolve against, read from its computed size. An absolute width/height is
    /// definite; under 'border-box' sizing the padding and border live inside it, under
    /// 'content-box' the content box is the size itself. A percentage is not resolved here —
    /// it needs the parent's size, which the box supplies on the later pass.</summary>
    private static bool DefiniteContainerSize(ComputedStyle cs, string type, out float w, out float h)
    {
        w = h = 0;
        bool wantBlock = type.Equals("size", StringComparison.OrdinalIgnoreCase);
        var viewportW = cs.ComputedViewportWidth > 0 ? cs.ComputedViewportWidth : 1024f;
        var viewportH = cs.ComputedViewportHeight > 0 ? cs.ComputedViewportHeight : 768f;
        var chromeW = cs.BorderLeftWidth + cs.BorderRightWidth + cs.PaddingLeft.ToPixels(0, cs.RootFontSize, viewportW, viewportH)
            + cs.PaddingRight.ToPixels(0, cs.RootFontSize, viewportW, viewportH);
        var chromeH = cs.BorderTopWidth + cs.BorderBottomWidth + cs.PaddingTop.ToPixels(0, cs.RootFontSize, viewportW, viewportH)
            + cs.PaddingBottom.ToPixels(0, cs.RootFontSize, viewportW, viewportH);
        bool borderBox = cs.BoxSizing == BoxSizingType.BorderBox;
        bool gotW = false;
        if (cs.Width is PixelLength pw) { gotW = true; w = borderBox ? pw.Value - chromeW : pw.Value; }
        bool gotH = false;
        if (wantBlock)
        {
            if (cs.Height is PixelLength ph) { gotH = true; h = borderBox ? ph.Value - chromeH : ph.Value; }
        }
        return gotW && (!wantBlock || gotH);
    }

    /// <summary>Whether a container condition reads the container's block size, which an
    /// 'inline-size' container does not expose. 'height' names it directly; 'orientation' and
    /// 'aspect-ratio' read it implicitly (measured: neither matches an inline-size container).</summary>
    private static bool QueriesBlockSize(string condition)
    {
        var c = condition.ToLowerInvariant();
        return c.Contains("height") || c.Contains("orientation") || c.Contains("aspect-ratio");
    }

    private static bool HasPseudoElement(string selectorText, string name)
    {
        string twoColons = "::" + name;
        string oneColon = ":" + name;
        int at = selectorText.IndexOf(twoColons, StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
            return true;
        at = selectorText.IndexOf(oneColon, StringComparison.OrdinalIgnoreCase);
        if (at < 0)
            return false;
        // A single colon counts only when it is not part of a double colon of a
        // different pseudo-element (e.g. "::before" handled above).
        return at == 0 || selectorText[at - 1] != ':';
    }

    /// <summary>Matches a style rule and, when it wins, records it with the
    /// matching selector's specificity and a monotonically increasing position
    /// so equal-specificity rules resolve by source order (per CSS cascading).</summary>
    private void MatchStyleRule(StyleRule rule, CssSelector selector, Element element, CascadeResolverState state,
        CascadeOrigin origin, int layerOrder, int treeOrder, ref int position)
    {
        if (_checker.Match(selector, element))
        {
            // ::-webkit-scrollbar-* rules style the scrollbar side-car, not the
            // element (mirrors TryCollectScrollbarStyle in the string cascade).
            var selectorText = rule.OriginalSelectorText ?? selector.ToComplexText();
            if (TryCollectScrollbarStyle(element, selectorText, rule.Properties))
                return;

            // Pseudo-element rules (::before / ::after) style generated content,
            // not the element itself: route their declarations to the element's
            // side-car exactly like the string cascade does, and skip the cascade.
            // The single-colon legacy spelling is accepted for these three
            // (CSS Selectors 3 §6.1, for backwards compatibility).
            if (HasPseudoElement(selectorText, "before"))
            {
                foreach (var p in rule.Properties.Properties)
                    (element.BeforeStyles ??= new Dictionary<string, string>())
                        [CssPropertyIdExtensions.BehaviourName(p.Name.ToCssString())] = p.Value.CssText();
                return;
            }
            if (HasPseudoElement(selectorText, "after"))
            {
                foreach (var p in rule.Properties.Properties)
                    (element.AfterStyles ??= new Dictionary<string, string>())
                        [CssPropertyIdExtensions.BehaviourName(p.Name.ToCssString())] = p.Value.CssText();
                return;
            }
            if (HasPseudoElement(selectorText, "marker"))
            {
                foreach (var p in rule.Properties.Properties)
                    (element.MarkerStyles ??= new Dictionary<string, string>())
                        [CssPropertyIdExtensions.BehaviourName(p.Name.ToCssString())] = p.Value.CssText();
                return;
            }
            if (HasPseudoElement(selectorText, "first-line"))
            {
                foreach (var p in rule.Properties.Properties)
                    (element.FirstLineStyles ??= new Dictionary<string, string>())
                        [CssPropertyIdExtensions.BehaviourName(p.Name.ToCssString())] = p.Value.CssText();
                return;
            }
            if (HasPseudoElement(selectorText, "first-letter"))
            {
                foreach (var p in rule.Properties.Properties)
                    (element.FirstLetterStyles ??= new Dictionary<string, string>())
                        [CssPropertyIdExtensions.BehaviourName(p.Name.ToCssString())] = p.Value.CssText();
                return;
            }
            if (HasPseudoElement(selectorText, "selection"))
            {
                foreach (var p in rule.Properties.Properties)
                    (element.SelectionStyles ??= new Dictionary<string, string>())
                        [CssPropertyIdExtensions.BehaviourName(p.Name.ToCssString())] = p.Value.CssText();
                return;
            }
            if (HasPseudoElement(selectorText, "placeholder"))
            {
                foreach (var p in rule.Properties.Properties)
                    (element.PlaceholderStyles ??= new Dictionary<string, string>())
                        [CssPropertyIdExtensions.BehaviourName(p.Name.ToCssString())] = p.Value.CssText();
                return;
            }

            selector.ComputeSpecificity();
            state.MatchedRules.Add(new MatchedRuleEntry
            {
                Properties = ExpandShorthands(rule.Properties),
                Priority = new CascadePriority(
                    origin, layerOrder, treeOrder, position++, false,
                    specificityA: selector.SpecificityA,
                    specificityB: selector.SpecificityB,
                    specificityC: selector.SpecificityC)
            });
            return;
        }
    }

    /// <summary>
    /// Expands shorthand declarations (margin, padding, border, font, ...) into
    /// their longhand parts with the same source order, so shorthands and the
    /// explicit longhands they imply compete on the same cascade slot. This is
    /// what the string cascade (ShorthandExpander.Expand) already does before
    /// matching; the Prism pipeline must mirror it or a shorthand would be
    /// applied as one property ID and lose to / overwrite its own longhands.
    /// </summary>
    internal CssPropertyValueSet ExpandShorthands(CssPropertyValueSet props)
    {
        if (_expansionCache.TryGetValue(props, out var cached) && cached.Version == props.Version)
            return cached.Expanded;
        var expanded = ExpandShorthandsUncached(props);
        _expansionCache[props] = (props.Version, expanded);
        return expanded;
    }

    private static CssPropertyValueSet ExpandShorthandsUncached(CssPropertyValueSet props)
    {
        bool needsExpansion = false;
        foreach (var p in props.Properties)
        {
            if (!p.Name.IsCustom && p.Name.Id != CssPropertyId.Variable && IsExpandableShorthand(CssPropertyIdExtensions.BehaviourName(p.Name.ToCssString())))
            {
                needsExpansion = true;
                break;
            }
        }
        if (!needsExpansion) return props;

        var result = new CssPropertyValueSet(props.ParserMode);
        foreach (var p in props.Properties)
        {
            if (p.Name.IsCustom || !IsExpandableShorthand(CssPropertyIdExtensions.BehaviourName(p.Name.ToCssString())))
            {
                result.SetLonghandProperty(p);
                continue;
            }

            string name = CssPropertyIdExtensions.BehaviourName(p.Name.ToCssString());
            string text = p.Value.CssText();

            // Shorthand values containing var() cannot be expanded until the
            // variables are resolved (which happens at apply time). Pass the
            // shorthand through as-is so the evaluator substitutes first.
            if (text.Contains("var(", StringComparison.OrdinalIgnoreCase))
            {
                result.SetLonghandProperty(p);
                continue;
            }

            // The same decision the CSSOM makes about this declaration, asked of the shorthand's own
            // text: a value the grammar refuses expands into longhands that are each valid on their
            // own, and the cascade would then honour a declaration the reference engine drops
            // (measured: 'text-decoration: underline red overline' paints no line at all). The text
            // is what the property set cannot ask — it lets a decoded value list past its own gate.
            if (!CssValueGrammar.TextIsValidFor(name, text)) continue;

            var expanded = ShorthandExpander.ExpandProperty(name, text);
            // An expansion with nothing in it is not a shorthand that described no longhand —
            // it is a value the grammar rejected ('background: url(a) text text'). A declaration
            // the grammar rejects might as well not have been written, so it resets nothing
            // either: wiping the controlled longhands below took a 'background-clip' the same
            // rule had put in front of the shorthand with it (measured).
            if (expanded.Count == 0) continue;
            // A shorthand resets every longhand it controls: declarations that
            // were already in the set (from earlier rules) must be removed before
            // the expansion is written, otherwise a later shorthand would merge
            // with an earlier one instead of resetting it.
            var reset = new HashSet<CssPropertyId>();
            foreach (var kv in expanded)
            {
                var one = CssParserImpl.ParseDeclarationBlock($"{kv.Key}: {kv.Value}", CssParserContext.Default());
                foreach (var sub in one.Properties)
                {
                    if (!sub.Name.IsCustom) reset.Add(sub.Name.Id);
                    result.SetLonghandProperty(p.IsImportant && !sub.IsImportant
                        ? new CssPropertyValue(sub.Name, sub.Value, true, sub.IsImplicit, sub.ShorthandId)
                        : sub);
                }
            }
            // Longhands the shorthand controls but did not emit (invalid/absent
            // tokens) still reset to their initial value: drop any stale entry.
            foreach (var id in ShorthandExpander.GetControlledLonghands(name))
                if (!reset.Contains(id) && id != CssPropertyId.Invalid)
                    result.RemoveProperty(id);
        }
        return result;
    }

    /// <summary>Whether a declaration is a shorthand the expander reads. The answer comes from the
    /// expander's own list of names, because a shorthand that is expanded in one place and checked
    /// for in another eventually stops being expanded at all (the 'offset' family was written to the
    /// cascade under its own name this way).</summary>
    private static bool IsExpandableShorthand(string name) => ShorthandExpander.IsShorthandName(name);

    private enum ScrollbarSlot { Bar, Thumb, Track, Corner, Button }

    /// <summary>
    /// Routes ::-webkit-scrollbar-* pseudo-element declarations into the element's
    /// <see cref="ScrollbarStyles"/> side-car. Returns false when the rule is not a
    /// scrollbar rule so normal cascade continues. Mirrors the string cascade.
    /// </summary>
    private static bool TryCollectScrollbarStyle(Element element, string selector, CssPropertyValueSet properties)
    {
        ScrollbarSlot? slot = GetScrollbarSlot(selector);
        if (slot == null)
            return false;

        element.ScrollbarCustom ??= new ScrollbarStyles();
        var target = slot.Value switch
        {
            ScrollbarSlot.Thumb => element.ScrollbarCustom.Thumb,
            ScrollbarSlot.Track => element.ScrollbarCustom.Track,
            ScrollbarSlot.Corner => element.ScrollbarCustom.Corner,
            _ => element.ScrollbarCustom.Bar,
        };

        foreach (var prop in properties.Properties)
        {
            var name = CssPropertyIdExtensions.BehaviourName(prop.Name.ToCssString()).ToLowerInvariant();
            var value = prop.Value?.CssText().Trim() ?? "";
            try
            {
                switch (name)
                {
                    case "background":
                    case "background-color":
                        target.Background = ColorParser.Parse(value);
                        break;
                    case "width" when slot == ScrollbarSlot.Bar:
                        if (TryParsePx(value, out var w)) { target.Thickness = (int)w; target.HasThickness = true; }
                        break;
                    case "height" when slot == ScrollbarSlot.Bar:
                        if (TryParsePx(value, out var hgt) && hgt > target.Thickness)
                        { target.Thickness = (int)hgt; target.HasThickness = true; }
                        break;
                    case "border-radius":
                        if (TryParsePx(value, out var r)) target.BorderRadius = Math.Max(0, r);
                        break;
                    case "border":
                    case "border-width":
                        if (TryParsePx(FirstToken(value), out var bw)) target.BorderWidth = bw;
                        break;
                    case "border-color":
                        target.BorderColor = ColorParser.Parse(LastToken(value));
                        break;
                }
            }
            catch { /* malformed declaration — ignore like the cascade does */ }
        }
        return true;

        static ScrollbarSlot? GetScrollbarSlot(string sel)
        {
            if (!sel.Contains("::-webkit-scrollbar", StringComparison.OrdinalIgnoreCase))
                return null;
            if (sel.Contains("scrollbar-thumb", StringComparison.OrdinalIgnoreCase)) return ScrollbarSlot.Thumb;
            if (sel.Contains("scrollbar-track-piece", StringComparison.OrdinalIgnoreCase)) return ScrollbarSlot.Track;
            if (sel.Contains("scrollbar-track", StringComparison.OrdinalIgnoreCase)) return ScrollbarSlot.Track;
            if (sel.Contains("scrollbar-corner", StringComparison.OrdinalIgnoreCase)) return ScrollbarSlot.Corner;
            if (sel.Contains("scrollbar-button", StringComparison.OrdinalIgnoreCase)) return ScrollbarSlot.Button;
            return ScrollbarSlot.Bar;
        }

        static bool TryParsePx(string v, out float px)
        {
            px = 0;
            v = v.Trim();
            if (v.EndsWith("px", StringComparison.OrdinalIgnoreCase) &&
                float.TryParse(v[..^2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out px)) return true;
            if (float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out px)) return true;
            return false;
        }

        static string FirstToken(string v) { int i = v.IndexOf(' '); return i > 0 ? v[..i] : v; }
        static string LastToken(string v) { int i = v.LastIndexOf(' '); return i > 0 ? v[(i + 1)..] : v; }
    }

    private void MatchInlineStyle(Element element, CascadeResolverState state)
    {
        var inlineText = element.GetAttribute("style");
        if (string.IsNullOrWhiteSpace(inlineText)) return;

        if (!_inlineParseCache.TryGetValue(inlineText, out var props))
        {
            props = CssParserImpl.ParseDeclarationBlock(inlineText, CssParserContext.Default());
            if (_inlineParseCache.Count < 4096)
                _inlineParseCache[inlineText] = props;
        }

        if (props.PropertyCount > 0)
        {
            // CSS Cascading 4 6.4: a style attribute is a separate cascade origin that
            // beats every normal declaration, so it must win on specificity rather than
            // source order (otherwise any class selector would override it). It still
            // loses to '!important' author declarations, which Compare() decides earlier.
            state.MatchedRules.Add(new MatchedRuleEntry
            {
                Properties = ExpandShorthands(props),
                Priority = new CascadePriority(CascadeOrigin.Author, 0, int.MaxValue, 0, false,
                    specificityA: int.MaxValue, specificityB: int.MaxValue, specificityC: int.MaxValue)
            });
        }
    }

    private static void InheritProperties(ComputedStyle style, ComputedStyle parent)
    {
        // Single definition lives in CssInheritance; this used to be a second, drifting copy
        // that had lost twenty-four inherited properties.
        Acrux.Core.Css.CssInheritance.Apply(style, parent);
    }


    private static void CollectNonDefaultProperties(ComputedStyle source, CssPropertyValueSet target)
    {
        // Only emit properties that differ from the initial values, otherwise the
        // registry fallback would act as an author rule that pins defaults (e.g.
        // font-family: Arial,sans-serif) and block inheritance from html.
        var def = new ComputedStyle();
        DumpColorIfDiff(CssPropertyId.Color, source.Color, def.Color, target);
        DumpFloatIfDiff(CssPropertyId.FontSize, source.FontSize, def.FontSize, target);
        if (source.FontWeight != def.FontWeight)
            target.SetProperty(CssPropertyId.FontWeight, new CssStringValue(((int)source.FontWeight).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if (source.FontFamily != def.FontFamily)
            target.SetProperty(CssPropertyId.FontFamily, new CssStringValue(source.FontFamily));
        if (source.FontStyle != def.FontStyle)
            target.SetProperty(CssPropertyId.FontStyle, CssIdentifierValue.Create(source.FontStyle switch
            {
                Dom.FontStyleType.Italic => CssValueId.Italic,
                Dom.FontStyleType.Oblique => CssValueId.Oblique,
                _ => CssValueId.Normal
            }));
        if (source.LineHeight != def.LineHeight)
            target.SetProperty(CssPropertyId.LineHeight, CssNumericLiteralValue.Create(source.LineHeight, CssUnitType.Number));
        if (source.Display != def.Display)
            target.SetProperty(CssPropertyId.Display, CssIdentifierValue.Create(DisplayToId(source.Display)));
        if (source.Position != def.Position)
            target.SetProperty(CssPropertyId.Position, CssIdentifierValue.Create(PositionToId(source.Position)));
        if (source.WhiteSpace != def.WhiteSpace)
            target.SetProperty(CssPropertyId.WhiteSpace, CssIdentifierValue.Create(WhiteSpaceToId(source.WhiteSpace)));
        if (source.TextAlign != def.TextAlign)
            target.SetProperty(CssPropertyId.TextAlign, CssIdentifierValue.Create(TextAlignToId(source.TextAlign)));
        if (source.BackgroundColor != def.BackgroundColor && source.BackgroundColor.HasValue)
            target.SetProperty(CssPropertyId.BackgroundColor, new CssColorValue(source.BackgroundColor.Value));
        DumpLengthIfDiff(CssPropertyId.MarginTop, source.MarginTop, def.MarginTop, target);
        DumpLengthIfDiff(CssPropertyId.MarginBottom, source.MarginBottom, def.MarginBottom, target);
        DumpLengthIfDiff(CssPropertyId.MarginLeft, source.MarginLeft, def.MarginLeft, target);
        DumpLengthIfDiff(CssPropertyId.MarginRight, source.MarginRight, def.MarginRight, target);
        DumpLengthIfDiff(CssPropertyId.PaddingTop, source.PaddingTop, def.PaddingTop, target);
        DumpLengthIfDiff(CssPropertyId.PaddingBottom, source.PaddingBottom, def.PaddingBottom, target);
        DumpLengthIfDiff(CssPropertyId.PaddingLeft, source.PaddingLeft, def.PaddingLeft, target);
        DumpLengthIfDiff(CssPropertyId.PaddingRight, source.PaddingRight, def.PaddingRight, target);
        if (source.BorderTopWidth != def.BorderTopWidth)
            target.SetProperty(CssPropertyId.BorderTopWidth, CssNumericLiteralValue.Create(source.BorderTopWidth, CssUnitType.Pixels));
        if (source.BorderRightWidth != def.BorderRightWidth)
            target.SetProperty(CssPropertyId.BorderRightWidth, CssNumericLiteralValue.Create(source.BorderRightWidth, CssUnitType.Pixels));
        if (source.BorderBottomWidth != def.BorderBottomWidth)
            target.SetProperty(CssPropertyId.BorderBottomWidth, CssNumericLiteralValue.Create(source.BorderBottomWidth, CssUnitType.Pixels));
        if (source.BorderLeftWidth != def.BorderLeftWidth)
            target.SetProperty(CssPropertyId.BorderLeftWidth, CssNumericLiteralValue.Create(source.BorderLeftWidth, CssUnitType.Pixels));
        if (source.Visibility != def.Visibility)
            target.SetProperty(CssPropertyId.Visibility, CssIdentifierValue.Create(
                source.Visibility == Dom.VisibilityType.Hidden ? CssValueId.Hidden :
                source.Visibility == Dom.VisibilityType.Collapse ? CssValueId.Collapse : CssValueId.Visible));
        if (source.Overflow != def.Overflow)
            target.SetProperty(CssPropertyId.Overflow, CssIdentifierValue.Create(OverflowToId(source.Overflow)));
        if (source.Float != def.Float)
            target.SetProperty(CssPropertyId.Float, CssIdentifierValue.Create(source.Float switch
            {
                Dom.FloatType.Left => CssValueId.Left,
                Dom.FloatType.Right => CssValueId.Right,
                Dom.FloatType.InlineStart => CssValueId.InlineStart,
                Dom.FloatType.InlineEnd => CssValueId.InlineEnd,
                _ => CssValueId.None
            }));
        if (source.TextTransform != def.TextTransform)
            target.SetProperty(CssPropertyId.TextTransform, new CssStringValue(source.TextTransform));
        if (source.TextDecoration != def.TextDecoration)
            target.SetProperty(CssPropertyId.TextDecoration, CssIdentifierValue.Create(source.TextDecoration switch
            {
                Dom.TextDecorationType.Underline => CssValueId.Underline,
                Dom.TextDecorationType.Overline => CssValueId.Overline,
                Dom.TextDecorationType.LineThrough => CssValueId.LineThrough,
                _ => CssValueId.None
            }));
        if (!string.IsNullOrEmpty(source.Cursor))
            target.SetProperty(CssPropertyId.Cursor, new CssStringValue(source.Cursor));
    }

    private static void DumpColorIfDiff(CssPropertyId id, SkiaSharp.SKColor value, SkiaSharp.SKColor def, CssPropertyValueSet target)
    {
        if (!Equals(value, def))
            target.SetProperty(id, new CssColorValue(value));
    }

    private static void DumpFloatIfDiff(CssPropertyId id, float value, float def, CssPropertyValueSet target)
    {
        if (value != def)
            target.SetProperty(id, CssNumericLiteralValue.Create(value, CssUnitType.Pixels));
    }

    private static void DumpLengthIfDiff(CssPropertyId id, Length value, Length def, CssPropertyValueSet target)
    {
        if (value == def) return;
        if (value is not PixelLength p) return;
        target.SetProperty(id, CssNumericLiteralValue.Create(p.Value, CssUnitType.Pixels));
    }

    private static CssValueId OverflowToId(Dom.OverflowType o) => o switch
    {
        Dom.OverflowType.Hidden => CssValueId.Hidden,
        Dom.OverflowType.Scroll => CssValueId.Scroll,
        Dom.OverflowType.Auto => CssValueId.Auto,
        _ => CssValueId.Visible
    };

    private static CssValueId DisplayToId(Dom.DisplayType d) => d switch
    {
        Dom.DisplayType.None => CssValueId.None,
        Dom.DisplayType.Block => CssValueId.Block,
        Dom.DisplayType.Inline => CssValueId.Inline,
        Dom.DisplayType.InlineBlock => CssValueId.InlineBlock,
        Dom.DisplayType.Flex => CssValueId.Flex,
        Dom.DisplayType.InlineFlex => CssValueId.InlineFlex,
        Dom.DisplayType.Grid => CssValueId.Grid,
        Dom.DisplayType.InlineGrid => CssValueId.InlineGrid,
        Dom.DisplayType.Table => CssValueId.Table,
        Dom.DisplayType.ListItem => CssValueId.Block,
        _ => CssValueId.Block
    };

    private static CssValueId PositionToId(Dom.PositionType p) => p switch
    {
        Dom.PositionType.Relative => CssValueId.Relative,
        Dom.PositionType.Absolute => CssValueId.Absolute,
        Dom.PositionType.Fixed => CssValueId.Fixed,
        Dom.PositionType.Sticky => CssValueId.Sticky,
        _ => CssValueId.Static
    };

    private static CssValueId WhiteSpaceToId(Dom.WhiteSpaceMode w) => w switch
    {
        Dom.WhiteSpaceMode.Pre => CssValueId.Pre,
        Dom.WhiteSpaceMode.PreWrap => CssValueId.PreWrap,
        Dom.WhiteSpaceMode.PreLine => CssValueId.PreLine,
        Dom.WhiteSpaceMode.Nowrap => CssValueId.Nowrap,
        _ => CssValueId.Normal
    };

    private static CssValueId TextAlignToId(Dom.TextAlignType t) => t switch
    {
        Dom.TextAlignType.Left => CssValueId.Left,
        Dom.TextAlignType.Right => CssValueId.Right,
        Dom.TextAlignType.Center => CssValueId.Center,
        Dom.TextAlignType.Justify => CssValueId.Justify,
        Dom.TextAlignType.End => CssValueId.End,
        _ => CssValueId.Start
    };
}