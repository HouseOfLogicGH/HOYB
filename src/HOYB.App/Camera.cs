using System.Numerics;

namespace HOYB.App;

public sealed class Camera
{
    public Vector3 Position = new(0, 14, -26);
    public float Yaw;            // radians; 0 looks toward +Z
    public float Pitch = -0.35f;
    public float MoveSpeed = 18f;

    private const float MinCameraHeight = 1.0f; // stays above the platform surface (Y=0) when zooming in

    private bool _flying;
    private float _flightT, _flightDuration;
    private Vector3 _flightFrom, _flightTo;
    private float _yawFrom, _yawTo, _pitchFrom, _pitchTo;

    public bool IsFlying => _flying;

    public Vector3 Forward => new(
        MathF.Sin(Yaw) * MathF.Cos(Pitch),
        MathF.Sin(Pitch),
        MathF.Cos(Yaw) * MathF.Cos(Pitch));

    public Vector3 Right => Vector3.Normalize(Vector3.Cross(Forward, Vector3.UnitY));

    public Matrix4x4 View => Matrix4x4.CreateLookAt(Position, Position + Forward, Vector3.UnitY);

    public Matrix4x4 Projection(float aspect) =>
        Matrix4x4.CreatePerspectiveFieldOfView(60f * MathF.PI / 180f, aspect, 0.1f, 4000f);

    public void FlyTo(Vector3 eye, Vector3 lookTarget, float seconds)
    {
        _flightFrom = Position;
        _flightTo = eye;
        var dir = Vector3.Normalize(lookTarget - eye);
        _yawFrom = Yaw;
        _pitchFrom = Pitch;
        _yawTo = MathF.Atan2(dir.X, dir.Z);
        _pitchTo = MathF.Asin(Math.Clamp(dir.Y, -1f, 1f));
        // take the short way around for yaw
        float dy = _yawTo - _yawFrom;
        while (dy > MathF.PI) dy -= 2 * MathF.PI;
        while (dy < -MathF.PI) dy += 2 * MathF.PI;
        _yawTo = _yawFrom + dy;
        _flightT = 0;
        _flightDuration = seconds;
        _flying = true;
    }

    public void CancelFlight() => _flying = false;

    /// <param name="move">local-space move input: X = strafe, Y = up/down, Z = forward.</param>
    /// <param name="zoom">mouse-wheel notches; positive glides forward along the view direction.</param>
    public void Update(float dt, Vector3 move, Vector2 lookDelta, float zoom)
    {
        if (zoom != 0)
        {
            // step grows with altitude so zooming feels the same up close and far out
            float step = MathF.Max(2.5f, MathF.Abs(Position.Y) * 0.22f);
            var next = Position + Forward * zoom * step;
            if (next.Y >= MinCameraHeight)
                Position = next;
            _flying = false;
        }

        if (lookDelta != Vector2.Zero)
        {
            Yaw += lookDelta.X * 0.0032f;
            Pitch = Math.Clamp(Pitch - lookDelta.Y * 0.0032f, -1.5f, 1.5f);
            _flying = false;
        }

        if (move != Vector3.Zero)
        {
            _flying = false;
            var flatForward = Vector3.Normalize(new Vector3(Forward.X, 0, Forward.Z));
            Position += (Right * move.X + Vector3.UnitY * move.Y + flatForward * move.Z) * MoveSpeed * dt;
        }

        if (_flying)
        {
            _flightT += dt / _flightDuration;
            if (_flightT >= 1f)
            {
                _flightT = 1f;
                _flying = false;
            }
            float s = _flightT * _flightT * (3f - 2f * _flightT); // smoothstep
            Position = Vector3.Lerp(_flightFrom, _flightTo, s);
            Yaw = _yawFrom + (_yawTo - _yawFrom) * s;
            Pitch = _pitchFrom + (_pitchTo - _pitchFrom) * s;
        }
    }
}
