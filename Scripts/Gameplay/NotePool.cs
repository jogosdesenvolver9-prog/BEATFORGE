namespace BeatForge.Gameplay;

/// <summary>Preallocates note view records; gameplay only rents/releases existing objects.</summary>
public sealed class NotePool
{
    public sealed class VisualNote
    {
        public bool Active;
        public int ChartIndex;
        public float Y;
        public float Height;
        public float Alpha;
    }

    private readonly VisualNote[] _items;
    public int Capacity => _items.Length;
    public VisualNote[] Items => _items;

    public NotePool(int capacity = 256)
    {
        _items = new VisualNote[Math.Max(32, capacity)];
        for (int i = 0; i < _items.Length; i++) _items[i] = new VisualNote();
    }

    public VisualNote? Rent(int chartIndex)
    {
        for (int i = 0; i < _items.Length; i++)
        {
            if (_items[i].Active) continue;
            _items[i].Active = true;
            _items[i].ChartIndex = chartIndex;
            _items[i].Y = 0;
            _items[i].Height = 18;
            _items[i].Alpha = 1;
            return _items[i];
        }
        return null;
    }

    public void Release(VisualNote item) => item.Active = false;
    public void ReleaseAll()
    {
        for (int i = 0; i < _items.Length; i++) _items[i].Active = false;
    }
}
