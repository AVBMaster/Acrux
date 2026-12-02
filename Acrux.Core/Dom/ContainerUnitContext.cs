namespace Acrux.Core.Dom;

/// <summary>
/// Container-query units (cqw/cqh/cqi/cqb/cqmin/cqmax) resolve against the nearest
/// ancestor that establishes a container, not the viewport (CSS Containment 3 §8).
/// Style resolution publishes the resolved container's inline and block sizes here
/// around the code that converts lengths, so the conversion reads the container
/// rather than falling back to the viewport.
/// </summary>
public static class ContainerUnitContext
{
    public readonly struct Size
    {
        public readonly float InlineSize;
        public readonly float BlockSize;
        public Size(float inlineSize, float blockSize)
        {
            InlineSize = inlineSize;
            BlockSize = blockSize;
        }
    }

    [ThreadStatic]
    private static Size? _current;

    public static Size? Current => _current;

    public readonly struct Scope : IDisposable
    {
        private readonly Size? _previous;
        internal Scope(Size? size)
        {
            _previous = _current;
            _current = size;
        }
        public void Dispose() => _current = _previous;
    }

    public static Scope Use(Size? size) => new(size);
}
