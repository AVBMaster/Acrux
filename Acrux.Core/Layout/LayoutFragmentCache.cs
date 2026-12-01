using System.Runtime.CompilerServices;
using Acrux.Core.Dom;
using Acrux.Core.Layout.Inline;
using Acrux.Core.Performance;

namespace Acrux.Core.Layout;

/// <summary>
/// Fragment cache for ordinary block-flow children. Entries survive across passes;
/// the ambient scope only ensures concurrent layout engines cannot share them.
/// </summary>
public sealed class LayoutFragmentCache : IDisposable
{
    private sealed class Entry
    {
        public ConstraintSpace Space;
        public long StyleVersion;
        public long ContentVersion;
        public long LayoutVersion;
        public LayoutResult Result = null!;
        public int SubtreeElementCount;
    }

    [ThreadStatic]
    private static LayoutFragmentCache? _ambient;

    /// <summary>The cache active on this thread, if a layout pass owns one.</summary>
    public static LayoutFragmentCache? Ambient => _ambient;

    private readonly ConditionalWeakTable<Element, Entry> _entries = new();
    private LayoutFragmentCache? _previous;
    private bool _disposed;

    public int LastPassVisited { get; private set; }
    public int LastPassSkipped { get; private set; }
    public int LastPassRelaid { get; private set; }

    public void ResetPassCounts()
    {
        LastPassVisited = 0;
        LastPassSkipped = 0;
        LastPassRelaid = 0;
    }

    /// <summary>Activate this cache for the current thread until disposal.</summary>
    public LayoutFragmentCache Activate()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(LayoutFragmentCache));
        _previous = _ambient;
        _ambient = this;
        return this;
    }

    public bool TryGet(Element element, in ConstraintSpace space, out LayoutResult result)
    {
        LastPassVisited++;
        result = null!;
        if (_disposed || !DirtyState.IsClean(element) ||
            !_entries.TryGetValue(element, out var entry) ||
            !entry.Space.MatchesForCache(space) ||
            entry.StyleVersion != DirtyState.GetStyleVersion(element) ||
            entry.ContentVersion != DirtyState.Get(element).ContentVersion ||
            entry.LayoutVersion != DirtyState.GetLayoutVersion(element) ||
            entry.SubtreeElementCount != DirtyState.Get(element).SubtreeElementCount)
            return false;

        LastPassSkipped += Math.Max(1, entry.SubtreeElementCount);
        result = DeepCopy(entry.Result);
        return true;
    }

    public void Store(Element element, in ConstraintSpace space, LayoutResult result)
    {
        LastPassVisited++;
        LastPassRelaid++;
        if (_disposed || !CanCacheResult(result)) return;

        var state = DirtyState.Get(element);
        int subtreeElements = CountElements(result.Fragment);
        _entries.AddOrUpdate(element, new Entry
        {
            Space = space,
            StyleVersion = state.StyleVersion,
            ContentVersion = state.ContentVersion,
            LayoutVersion = state.LayoutVersion,
            Result = DeepCopy(result),
            SubtreeElementCount = subtreeElements,
        });
        state.SubtreeElementCount = subtreeElements;
        DirtyState.ClearAll(element);
    }

    /// <summary>Only successful, unfragmented ordinary block-flow results are reusable.</summary>
    internal static bool CanCacheResult(LayoutResult? result)
    {
        if (result == null || result.Status != EStatus.Success ||
            result.BreakToken != null || result.EarlyBreakValue != null || result.HasForcedBreak ||
            (result.ExclusionSpaceValue?.HasExclusions ?? false) ||
            result.ConstraintSpaceForCaching?.HasBlockFragmentation == true ||
            (result.ConstraintSpaceForCaching?.ExclusionSpace?.HasExclusions ?? false))
            return false;
        return CanCacheFragment(result.Fragment);
    }

    private static bool CanCacheFragment(BoxFragment fragment)
    {
        if (fragment.IsFloating || fragment.IsInlineBox || fragment.IsBlockInInline ||
            fragment.IsOutOfFlowPositioned || fragment.IsFragmentationContextRoot ||
            fragment.IsFragmentainerBox || fragment.BreakToken != null || fragment.IsMultiColumn)
            return false;

        foreach (var line in fragment.Lines)
        {
            if (line.ForcedBreakOwner != null) return false;
            foreach (var run in line.Runs)
                if (run.AtomicInlineBox != null && !CanCacheFragment(run.AtomicInlineBox)) return false;
        }

        foreach (var child in fragment.Children)
            if (!CanCacheFragment(child)) return false;
        return true;
    }

    private static int CountElements(BoxFragment fragment)
    {
        int count = fragment.Element == null ? 0 : 1;
        foreach (var child in fragment.Children) count += CountElements(child);
        foreach (var line in fragment.Lines)
            foreach (var run in line.Runs)
                if (run.Element != null) count++;
        return count;
    }

    private static LayoutResult DeepCopy(LayoutResult source) => new()
    {
        Status = source.Status,
        Fragment = DeepCopy(source.Fragment),
        IntrinsicBlockSize = source.IntrinsicBlockSize,
        BfcLineOffset = source.BfcLineOffset,
        BfcBlockOffset = source.BfcBlockOffset,
        BfcBlockOffsetValue = source.BfcBlockOffsetValue,
        LineBoxBfcBlockOffset = source.LineBoxBfcBlockOffset,
        IsSelfCollapsing = source.IsSelfCollapsing,
        IsPushedByFloats = source.IsPushedByFloats,
        EndMarginStrut = source.EndMarginStrut,
        HasForcedBreak = source.HasForcedBreak,
        SubtreeModifiedMarginStrut = source.SubtreeModifiedMarginStrut,
        AnnotationOverflow = source.AnnotationOverflow,
        BlockEndAnnotationSpace = source.BlockEndAnnotationSpace,
        TrimBlockEndBy = source.TrimBlockEndBy,
        ClearanceAfterLine = source.ClearanceAfterLine,
        AdjoiningObjectTypes = source.AdjoiningObjectTypes,
        HasAdjoiningObjectDescendants = source.HasAdjoiningObjectDescendants,
        ExclusionSpaceValue = source.ExclusionSpaceValue?.Copy(),
        LinesUntilClamp = source.LinesUntilClamp,
        EarlyBreakValue = source.EarlyBreakValue,
        LineCount = source.LineCount,
        IsBlockEndTrimmableLine = source.IsBlockEndTrimmableLine,
        BreakToken = source.BreakToken,
        ConstraintSpaceForCaching = source.ConstraintSpaceForCaching,
    };

    private static BoxFragment DeepCopy(BoxFragment source)
    {
        var copy = new BoxFragment
        {
            InlineOffset = source.InlineOffset,
            BlockOffset = source.BlockOffset,
            InlineSize = source.InlineSize,
            BlockSize = source.BlockSize,
            MarginLeft = source.MarginLeft,
            MarginTop = source.MarginTop,
            MarginRight = source.MarginRight,
            MarginBottom = source.MarginBottom,
            BorderLeft = source.BorderLeft,
            BorderTop = source.BorderTop,
            BorderRight = source.BorderRight,
            BorderBottom = source.BorderBottom,
            PaddingLeft = source.PaddingLeft,
            PaddingTop = source.PaddingTop,
            PaddingRight = source.PaddingRight,
            PaddingBottom = source.PaddingBottom,
            Element = source.Element,
            GutterInlineReservation = source.GutterInlineReservation,
            IsMultiColumn = source.IsMultiColumn,
            UsedColumnCount = source.UsedColumnCount,
            ColumnInlineSize = source.ColumnInlineSize,
            ColumnProgression = source.ColumnProgression,
            FragmentItems = DeepCopy(source.FragmentItems),
            ReusableBox = source.ReusableBox,
            IsFloating = source.IsFloating,
            IsInlineBox = source.IsInlineBox,
            IsBlockInInline = source.IsBlockInInline,
            IsOutOfFlowPositioned = source.IsOutOfFlowPositioned,
            LayoutObject = source.LayoutObject,
            IsFirstForNode = source.IsFirstForNode,
            BreakToken = source.BreakToken,
            IsFragmentationContextRoot = source.IsFragmentationContextRoot,
            IsFragmentainerBox = source.IsFragmentainerBox,
        };
        foreach (var child in source.Children) copy.Children.Add(DeepCopy(child));
        foreach (var line in source.Lines) copy.Lines.Add(DeepCopy(line));
        return copy;
    }

    private static BoxLine DeepCopy(BoxLine source)
    {
        var copy = new BoxLine
        {
            InlineOffset = source.InlineOffset,
            BlockOffset = source.BlockOffset,
            InlineSize = source.InlineSize,
            BlockSize = source.BlockSize,
            BaselineOffset = source.BaselineOffset,
            ForcedBreakOwner = source.ForcedBreakOwner,
        };
        foreach (var run in source.Runs) copy.Runs.Add(DeepCopy(run));
        return copy;
    }

    private static BoxRun DeepCopy(BoxRun source) => new()
    {
        Text = source.Text,
        Element = source.Element,
        Node = source.Node,
        InlineOffset = source.InlineOffset,
        InlineSize = source.InlineSize,
        BlockOffset = source.BlockOffset,
        BlockSize = source.BlockSize,
        IsBreakOpportunity = source.IsBreakOpportunity,
        IsAtomicInline = source.IsAtomicInline,
        AtomicInlineBox = source.AtomicInlineBox == null ? null : DeepCopy(source.AtomicInlineBox),
        BaselineOffset = source.BaselineOffset,
        BaselineShift = source.BaselineShift,
        IsLineBreak = source.IsLineBreak,
        FontSize = source.FontSize,
        FontFamily = source.FontFamily,
        FontWeight = source.FontWeight,
        Italic = source.Italic,
        Color = source.Color,
    };

    private static FragmentItems? DeepCopy(FragmentItems? source)
    {
        if (source == null) return null;
        var copy = new FragmentItems
        {
            NormalText = source.NormalText,
            FirstLineText = source.FirstLineText,
            SizeOfEarlierFragments = source.SizeOfEarlierFragments,
        };
        foreach (var item in source.Items)
        {
            copy.Append(new FragmentItem(item.Type)
            {
                Text = item.Text,
                TextOffset = item.TextOffset,
                ShapeResult = item.ShapeResult,
                LayoutObject = item.LayoutObject,
                Offset = item.Offset,
                Size = item.Size,
                BaselineOffset = item.BaselineOffset,
                DescendantsCount = item.DescendantsCount,
                LineBoxFragment = item.LineBoxFragment,
                IsFirstForNode = item.IsFirstForNode,
                IsLastForNode = item.IsLastForNode,
                IsOpaqueToHitTesting = item.IsOpaqueToHitTesting,
            });
        }
        return copy;
    }

    public void Deactivate()
    {
        if (ReferenceEquals(_ambient, this)) _ambient = _previous;
        _previous = null;
    }

    public void Dispose() => Deactivate();
}
