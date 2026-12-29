using System;
using System.Collections.Generic;
using System.Linq;

namespace FlowDesk.Services;

public sealed class Pearl
{
    public double X, Y, Vx, Vy, R;
    /// <summary>-1 in the top globe (time left), 1 in the bottom globe (time spent).</summary>
    public int Side = -1;
    /// <summary>Which globe side it was coloured for: true when it belongs to a break.</summary>
    public bool Break;
    /// <summary>0 = still "left" coloured, 1 = fully turned to a "spent" pearl.</summary>
    public double Spent;
    public double Size;
    public bool Leaving;
    /// <summary>0..1 on the way through the collar, or null when not passing.</summary>
    public double? Passing;
    internal double FromX, FromY, Px, Py, BounceX, BounceY, RestX, RestY;
}

/// <summary>What the timer is doing right now, as far as the timepiece cares.</summary>
public readonly record struct PearlInput(bool Ready, bool Break, double Elapsed, double Duration, bool Running);

/// <summary>
/// Two globes joined by a collar. Every pearl is one minute: it waits in the top globe and
/// drops to the bottom when its minute is over. No drawing here, so it can be tested on its own.
/// </summary>
public sealed class PearlSim
{
    public const double Globe = 106, Offset = 110;
    private const double Step = 1.0 / 240, Gravity = 1500, TurnSeconds = 1.7;

    private readonly Random _random = new();
    private bool _isBreak, _finishing, _turnQueued, _turning, _pouring, _spin;
    private double _now, _turnAt, _turnStart, _released = -1, _spawned = -1, _left = double.MaxValue, _debt;
    private double _restCheck, _awakeSince;

    public List<Pearl> Pearls { get; } = new();
    public double Angle { get; private set; }
    /// <summary>True when nothing moves, so neither physics nor drawing needs to run.</summary>
    public bool Asleep { get; private set; }
    public bool ReduceMotion { get; set; }
    public bool Turning => _turnQueued || _turning;

    public event Action<double>? Clinked;
    public event Action? MinutePassed;
    public event Action? Turned;

    public int LeftCount => Pearls.Count(p => !p.Leaving && p.Side < 0);
    public int SpentCount => Pearls.Count(p => !p.Leaving && p.Side > 0);

    public static int CountFor(double durationSeconds) => Math.Max(1, (int)Math.Ceiling(durationSeconds / 60 - 1e-6));
    private static double RadiusFor(int count) => Math.Min(25, Math.Sqrt(.6 * Globe * Globe / count));

    public void Wake()
    {
        Asleep = false;
        _awakeSince = _restCheck = _now;
        foreach (var p in Pearls) (p.RestX, p.RestY) = (double.NaN, 0);
    }

    /// <summary>Taps the glass at a point (relative to the collar) so the pearls hop.</summary>
    public bool Tap(double x, double y)
    {
        var side = y < 0 ? -1 : 1;
        if (Turning || Math.Sqrt(x * x + (y - side * Offset) * (y - side * Offset)) > Globe) return false;
        Wake();
        foreach (var p in Pearls.Where(p => p.Side == side && p.Passing == null))
        {
            p.Vx += (p.X - x) * 2.2 + Range(-60, 60);
            p.Vy -= Range(120, 330);
        }

        return true;
    }

    public void Update(double seconds, PearlInput input)
    {
        seconds = Math.Clamp(seconds, 0, .05);
        _now += seconds;
        var count = CountFor(input.Duration);
        var radius = RadiusFor(count);
        var want = input.Ready ? 0 : Math.Min(count, (int)(input.Elapsed / 60 + 1e-6));
        var spent = Pearls.Count(p => !p.Leaving && (p.Side > 0 || p.Passing != null));

        var left = input.Ready ? double.MaxValue : input.Duration - input.Elapsed;
        var changed = input.Break != _isBreak;
        if (changed && _left < 1.5) _finishing = true;
        _left = left;
        _isBreak = input.Break;

        if (!Turning && (changed || _finishing || spent > want))
        {
            // At the end of a session the last pearls drop before the piece turns over.
            _turnQueued = true;
            _pouring = _finishing;
            _turnAt = _now + (_finishing ? 1.15 : 0);
            _finishing = false;
            Wake();
        }

        if (_turnQueued) want = _pouring ? int.MaxValue : 0;
        if (_turnQueued && _now >= _turnAt && Pearls.All(p => p.Passing == null)) BeginTurn(count);
        if (_turning) ContinueTurn();
        else if (!_turnQueued) MatchCount(count, radius);

        if (!_turning && want > spent && _now - _released > .075)
        {
            var next = Pearls.Where(p => !p.Leaving && p.Side < 0 && p.Passing == null).MaxBy(p => p.Y);
            if (next != null)
            {
                Wake();
                _released = _now;
                (next.Passing, next.FromX, next.FromY) = (0, next.X, next.Y);
                if (input.Running && !_turnQueued && want - spent == 1) MinutePassed?.Invoke();
            }
        }

        if (Asleep) return;
        Ease(seconds, radius);
        for (_debt += seconds; _debt >= Step; _debt -= Step) Advance();
        CheckRest(radius);
    }

    private void BeginTurn(int count)
    {
        var bottom = Pearls.Where(p => !p.Leaving && p.Side > 0).ToList();
        foreach (var p in Pearls.Where(p => p.Side < 0)) p.Leaving = true;
        for (var i = 0; i < bottom.Count; i++)
        {
            if (i < count) bottom[i].Break = _isBreak;
            else bottom[i].Leaving = true;
        }

        _turnQueued = _pouring = false;
        _turning = true;
        _turnStart = _now;
        _spin = bottom.Count > 0;
        Wake();
        if (_spin) Turned?.Invoke();
    }

    private void ContinueTurn()
    {
        var q = !_spin || ReduceMotion ? 1 : Math.Min(1, (_now - _turnStart) / TurnSeconds);
        Angle = Math.PI * (q < .5 ? 8 * Math.Pow(q, 4) : 1 - Math.Pow(-2 * q + 2, 4) / 2);
        if (q < 1) return;
        if (_spin)
        {
            // Half a turn of a symmetrical vessel looks the same as no turn with everything mirrored.
            foreach (var p in Pearls) (p.X, p.Y, p.Vx, p.Vy, p.Side) = (-p.X, -p.Y, -p.Vx, -p.Vy, -p.Side);
        }

        Angle = 0;
        _turning = false;
        Wake();
    }

    private void MatchCount(int count, double radius)
    {
        var present = Pearls.Count(p => !p.Leaving);
        if (present < count && _now - _spawned > Math.Min(.035, 1.1 / count))
        {
            Wake();
            _spawned = _now;
            Pearls.Add(new Pearl
            {
                X = Range(-46, 46), Y = -Offset - Globe * .55, Vx = Range(-60, 60), Vy = Range(0, 120),
                R = radius, Break = _isBreak
            });
        }
        else if (present > count)
        {
            Wake();
            foreach (var p in Pearls.Where(p => !p.Leaving && p.Side < 0).Take(present - count)) p.Leaving = true;
        }
    }

    private void Ease(double dt, double radius)
    {
        foreach (var p in Pearls)
        {
            p.R += (radius - p.R) * Math.Min(1, dt * 7);
            p.Size += ((p.Leaving ? 0 : 1) - p.Size) * Math.Min(1, dt * (p.Leaving ? 7 : 11));
            var spent = _turning ? 0 : p.Side > 0 || p.Passing > .45 ? 1 : 0;
            p.Spent += (spent - p.Spent) * Math.Min(1, dt * (_turning ? 2.5 : 9));
            if (p.Passing is not { } t) continue;

            t = Math.Min(1, t + dt / .34);
            var e = t * t * (3 - 2 * t);
            p.X = p.FromX * (1 - Math.Min(1, e * 1.6));
            p.Y = p.FromY + (Offset - Globe + p.R + 4 - p.FromY) * e;
            p.Passing = t;
            if (t < 1) continue;
            (p.Passing, p.Side, p.Vx, p.Vy) = (null, 1, Range(-70, 70), 230);
        }

        Pearls.RemoveAll(p => p.Leaving && p.Size < .03);
    }

    private void Advance()
    {
        double gx = Gravity * Math.Sin(Angle), gy = Gravity * Math.Cos(Angle);
        foreach (var p in Pearls)
        {
            if (p.Passing != null) continue;
            p.Vx += gx * Step;
            p.Vy += gy * Step;
            (p.Px, p.Py) = (p.X, p.Y);
            p.X += p.Vx * Step;
            p.Y += p.Vy * Step;
            p.BounceX = p.BounceY = 0;
        }

        for (var pass = 0; pass < 3; pass++)
        {
            for (var i = 0; i < Pearls.Count; i++)
            {
                var a = Pearls[i];
                if (a.Passing != null) continue;
                for (var j = i + 1; j < Pearls.Count; j++)
                {
                    var b = Pearls[j];
                    if (b.Side != a.Side || b.Passing != null) continue;
                    double dx = b.X - a.X, dy = b.Y - a.Y, reach = a.R * a.Size + b.R * b.Size, square = dx * dx + dy * dy;
                    if (square >= reach * reach || square < 1e-6) continue;
                    var distance = Math.Sqrt(square);
                    double nx = dx / distance, ny = dy / distance, push = (reach - distance) / 2;
                    if (pass == 0)
                    {
                        var speed = (a.Vx - b.Vx) * nx + (a.Vy - b.Vy) * ny;
                        if (speed > 90)
                        {
                            var bounce = speed * .3;
                            a.BounceX -= nx * bounce; a.BounceY -= ny * bounce;
                            b.BounceX += nx * bounce; b.BounceY += ny * bounce;
                            Clinked?.Invoke(speed);
                        }
                    }

                    a.X -= nx * push; a.Y -= ny * push;
                    b.X += nx * push; b.Y += ny * push;
                }
            }

            foreach (var p in Pearls)
            {
                if (p.Passing != null) continue;
                double dy = p.Y - p.Side * Offset, distance = Math.Sqrt(p.X * p.X + dy * dy), room = Globe - 3 - p.R;
                if (distance <= room) continue;
                double nx = p.X / distance, ny = dy / distance;
                if (pass == 0)
                {
                    var speed = p.Vx * nx + p.Vy * ny;
                    if (speed > 90)
                    {
                        p.BounceX -= nx * speed * .38;
                        p.BounceY -= ny * speed * .38;
                        Clinked?.Invoke(speed);
                    }
                }

                p.X = nx * room;
                p.Y = p.Side * Offset + ny * room;
            }
        }

        foreach (var p in Pearls)
        {
            if (p.Passing != null) continue;
            p.Vx = (p.X - p.Px) / Step * .996 + p.BounceX;
            p.Vy = (p.Y - p.Py) / Step * .996 + p.BounceY;
            var speed = Math.Sqrt(p.Vx * p.Vx + p.Vy * p.Vy);
            if (speed < 22) (p.Vx, p.Vy) = (p.Vx * .88, p.Vy * .88); // friction, so a settled heap stops creeping
            if (speed > 1400) (p.Vx, p.Vy) = (p.Vx * 1400 / speed, p.Vy * 1400 / speed);
        }
    }

    // The whole heap goes to sleep together once no pearl has visibly moved for a moment. A single
    // pearl never stops by itself, so none can hang in the air after the ones below it have gone.
    private void CheckRest(double radius)
    {
        if (Turning || _now - _restCheck < .4) return;
        _restCheck = _now;
        var still = true;
        foreach (var p in Pearls)
        {
            var moved = Math.Abs(p.X - p.RestX) + Math.Abs(p.Y - p.RestY);
            if (!(moved < .5) || p.Passing != null || p.Leaving || p.Size < .99 || Math.Abs(p.R - radius) > .05
                || Math.Abs(p.Spent - (p.Side > 0 ? 1 : 0)) > .01) still = false;
            (p.RestX, p.RestY) = (p.X, p.Y);
        }

        if (!still && _now - _awakeSince < 6) return;
        Asleep = true;
        foreach (var p in Pearls) p.Vx = p.Vy = 0;
    }

    private double Range(double from, double to) => from + _random.NextDouble() * (to - from);
}
