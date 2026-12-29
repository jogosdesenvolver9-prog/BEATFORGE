namespace BeatForge.Gameplay;

/// <summary>Independent per-finger router. No global gesture state is shared between fingers.</summary>
public sealed class InputRouter
{
    public const float LaneLeft = 24.0f;
    public const float LaneWidth = 98.0f;
    public const float LaneRight = LaneLeft + LaneWidth * 4.0f;
    public static bool IsInsidePlayfieldX(float x) => x >= LaneLeft && x < LaneRight;
    private sealed class FingerState
    {
        public bool Active;
        public int Lane;
        public float X;
        public float Y;
        public float StartX;
        public float StartY;
    }

    private readonly FingerState[] _fingers = new FingerState[16];
    public event Action<int, int, float, float>? Pressed;
    public event Action<int, int, int, float, float>? Dragged;
    public event Action<int, int, float, float>? Released;

    public InputRouter()
    {
        for (int i = 0; i < _fingers.Length; i++) _fingers[i] = new FingerState();
    }

    public static int LaneFromX(float x)
    {
        return Math.Clamp((int)((x - LaneLeft) / LaneWidth), 0, 3);
    }

    public void TouchDown(int fingerIndex, float x, float y)
    {
        if ((uint)fingerIndex >= _fingers.Length || !IsInsidePlayfieldX(x)) return;
        FingerState state = _fingers[fingerIndex];
        state.Active = true;
        state.Lane = LaneFromX(x);
        state.X = state.StartX = x;
        state.Y = state.StartY = y;
        Pressed?.Invoke(fingerIndex, state.Lane, x, y);
    }

    public void TouchMove(int fingerIndex, float x, float y)
    {
        if ((uint)fingerIndex >= _fingers.Length) return;
        FingerState state = _fingers[fingerIndex];
        if (!state.Active) return;
        int nextLane = LaneFromX(x);
        if (nextLane != state.Lane || Math.Abs(y - state.StartY) >= 34.0f)
        {
            Dragged?.Invoke(fingerIndex, state.Lane, nextLane, x - state.X, y - state.Y);
            state.Lane = nextLane;
        }
        state.X = x;
        state.Y = y;
    }

    public void TouchUp(int fingerIndex, float x, float y)
    {
        if ((uint)fingerIndex >= _fingers.Length) return;
        FingerState state = _fingers[fingerIndex];
        if (!state.Active) return;
        Released?.Invoke(fingerIndex, state.Lane, x, y);
        state.Active = false;
    }

    public void Reset()
    {
        for (int i = 0; i < _fingers.Length; i++) _fingers[i].Active = false;
    }
}
