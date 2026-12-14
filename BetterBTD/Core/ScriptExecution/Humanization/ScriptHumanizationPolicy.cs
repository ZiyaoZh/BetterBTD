using BetterBTD.Models.ScriptExecution;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Core.ScriptExecution.Humanization;

public sealed class ScriptHumanizationPolicy : IScriptHumanizationPolicy
{
    private const double ReferenceWidth = 1920d;
    private const double ReferenceHeight = 1080d;
    private const double MinimumTrajectoryDistancePixels = 4d;

    private readonly object _randomSync = new();
    private readonly Random _random;
    private readonly ProfileParameters _parameters;

    private ScriptHumanizationPolicy(
        ScriptExecutionHumanizationProfile profile,
        ProfileParameters parameters,
        Random random)
    {
        Profile = profile;
        _parameters = parameters;
        _random = random ?? throw new ArgumentNullException(nameof(random));
    }

    public static IScriptHumanizationPolicy Off { get; } = new DisabledScriptHumanizationPolicy();

    public ScriptExecutionHumanizationProfile Profile { get; }

    public bool IsEnabled => true;

    public static IScriptHumanizationPolicy Create(
        ScriptExecutionHumanizationProfile profile,
        Random? random = null)
    {
        return profile switch
        {
            ScriptExecutionHumanizationProfile.Subtle => new ScriptHumanizationPolicy(
                profile,
                ProfileParameters.Subtle,
                random ?? Random.Shared),
            ScriptExecutionHumanizationProfile.Natural => new ScriptHumanizationPolicy(
                profile,
                ProfileParameters.Natural,
                random ?? Random.Shared),
            _ => Off
        };
    }

    public static ScriptExecutionHumanizationProfile ParseProfile(string? profileName)
    {
        return Enum.TryParse<ScriptExecutionHumanizationProfile>(profileName, ignoreCase: true, out var profile) &&
               Enum.IsDefined(profile)
            ? profile
            : ScriptExecutionHumanizationProfile.Natural;
    }

    public int SampleDelayMilliseconds(int baseMilliseconds, ScriptDelayKind kind)
    {
        if (baseMilliseconds <= 0)
        {
            return 0;
        }

        var spec = _parameters.GetDelaySpec(kind);
        var z = SampleRightSkewedNormal();
        var ratio = 1d + spec.MeanBias + (z * spec.StdDevRatio);
        var sampled = (long)Math.Round(baseMilliseconds * ratio, MidpointRounding.AwayFromZero);

        var minAllowed = Math.Max((long)spec.FloorMilliseconds, (long)Math.Floor(baseMilliseconds * spec.MinRatio));
        var maxByRatio = (long)Math.Ceiling(baseMilliseconds * spec.MaxRatio) + spec.ExtraUpperPaddingMilliseconds;
        var maxAllowed = spec.MaxDeltaMilliseconds > 0
            ? Math.Min(maxByRatio, (long)baseMilliseconds + spec.MaxDeltaMilliseconds)
            : maxByRatio;

        if (spec.MaxDeltaMilliseconds > 0)
        {
            minAllowed = Math.Max(minAllowed, (long)baseMilliseconds - spec.MaxDeltaMilliseconds);
        }

        if (minAllowed > maxAllowed)
        {
            minAllowed = Math.Min((long)baseMilliseconds, maxAllowed);
        }

        var lower = Math.Clamp(minAllowed, 0L, int.MaxValue);
        var upper = Math.Clamp(Math.Max(minAllowed, maxAllowed), lower, int.MaxValue);
        return (int)Math.Clamp(sampled, lower, upper);
    }

    public int SampleMouseMoveSettleMilliseconds(int baseMilliseconds)
    {
        if (baseMilliseconds <= 0)
        {
            return 0;
        }

        return SampleBoundedTiming(
            baseMilliseconds,
            _parameters.MouseMoveSettleBias,
            _parameters.MouseMoveSettleStdDevRatio,
            _parameters.MouseMoveSettleMinMs,
            _parameters.MouseMoveSettleMaxMs);
    }

    public int SampleClickHoldMilliseconds(int baseMilliseconds)
    {
        if (baseMilliseconds <= 0)
        {
            return 0;
        }

        var minMs = Math.Max(15, Math.Min(baseMilliseconds, _parameters.ClickHoldMinMs));
        var maxMs = Math.Max(baseMilliseconds + _parameters.ClickHoldMaxExtraMs, _parameters.ClickHoldMaxMs);
        return SampleBoundedTiming(
            baseMilliseconds,
            _parameters.ClickHoldBias,
            _parameters.ClickHoldStdDevRatio,
            minMs,
            maxMs);
    }

    public int SampleDoubleClickIntervalMilliseconds(int baseMilliseconds)
    {
        if (baseMilliseconds <= 0)
        {
            return 0;
        }

        var minMs = Math.Max(30, (int)Math.Floor(baseMilliseconds * _parameters.DoubleClickMinRatio));
        var maxMs = Math.Max(minMs, (int)Math.Ceiling(baseMilliseconds * _parameters.DoubleClickMaxRatio));
        return SampleBoundedTiming(
            baseMilliseconds,
            _parameters.DoubleClickBias,
            _parameters.DoubleClickStdDevRatio,
            minMs,
            maxMs);
    }

    public int SampleKeyPressHoldMilliseconds(int baseMilliseconds)
    {
        if (baseMilliseconds <= 0)
        {
            return 0;
        }

        var minMs = Math.Max(14, Math.Min(baseMilliseconds, _parameters.KeyHoldMinMs));
        var maxMs = Math.Max(baseMilliseconds + _parameters.KeyHoldMaxExtraMs, _parameters.KeyHoldMaxMs);
        return SampleBoundedTiming(
            baseMilliseconds,
            _parameters.KeyHoldBias,
            _parameters.KeyHoldStdDevRatio,
            minMs,
            maxMs);
    }

    public int SampleCombinationSettleMilliseconds(int baseMilliseconds)
    {
        if (baseMilliseconds <= 0)
        {
            return 0;
        }

        return SampleBoundedTiming(
            baseMilliseconds,
            _parameters.CombinationSettleBias,
            _parameters.CombinationSettleStdDevRatio,
            _parameters.CombinationSettleMinMs,
            _parameters.CombinationSettleMaxMs);
    }

    public WpfPoint ApplyClickOffset(WpfPoint scriptCoordinate, ScriptClickPrecision precision)
    {
        if (precision != ScriptClickPrecision.Area || _parameters.ClickAreaMaxRadiusPixels <= 0d)
        {
            return scriptCoordinate;
        }

        var sigma = _parameters.ClickAreaMaxRadiusPixels / 2.2d;
        var dx = NextGaussian() * sigma;
        var dy = NextGaussian() * sigma;
        var radius = Math.Sqrt((dx * dx) + (dy * dy));
        if (radius > _parameters.ClickAreaMaxRadiusPixels && radius > 0d)
        {
            var scale = _parameters.ClickAreaMaxRadiusPixels / radius;
            dx *= scale;
            dy *= scale;
        }

        var targetX = Math.Clamp(scriptCoordinate.X + dx, 0d, ReferenceWidth);
        var targetY = Math.Clamp(scriptCoordinate.Y + dy, 0d, ReferenceHeight);
        return new WpfPoint(Math.Round(targetX, 2), Math.Round(targetY, 2));
    }

    public IReadOnlyList<CursorTrajectoryStep> BuildCursorTrajectory(
        WpfPoint startScreenCoordinate,
        WpfPoint targetScreenCoordinate)
    {
        var deltaX = targetScreenCoordinate.X - startScreenCoordinate.X;
        var deltaY = targetScreenCoordinate.Y - startScreenCoordinate.Y;
        var distance = Math.Sqrt((deltaX * deltaX) + (deltaY * deltaY));

        if (!double.IsFinite(distance) || distance < MinimumTrajectoryDistancePixels)
        {
            return [new CursorTrajectoryStep(targetScreenCoordinate, 0)];
        }

        var stepCount = Math.Clamp(
            (int)Math.Round(distance / _parameters.TrajectoryPixelsPerStep, MidpointRounding.AwayFromZero),
            _parameters.TrajectoryMinSteps,
            _parameters.TrajectoryMaxSteps);

        var totalDurationMs = ComputeTrajectoryDurationMilliseconds(distance);

        // Quadratic Bezier control point offset perpendicular to the start->target segment.
        var midX = (startScreenCoordinate.X + targetScreenCoordinate.X) * 0.5d;
        var midY = (startScreenCoordinate.Y + targetScreenCoordinate.Y) * 0.5d;
        var normalX = -deltaY / distance;
        var normalY = deltaX / distance;

        var rawCurvature = NextGaussian() * (_parameters.TrajectoryCurvatureRatio * distance);
        var clampedCurvature = Math.Clamp(
            rawCurvature,
            -_parameters.TrajectoryMaxCurvaturePixels,
            _parameters.TrajectoryMaxCurvaturePixels);

        var controlX = midX + (normalX * clampedCurvature);
        var controlY = midY + (normalY * clampedCurvature);

        var steps = new CursorTrajectoryStep[stepCount];
        var weights = new double[stepCount];
        var weightSum = 0d;

        for (var i = 0; i < stepCount; i++)
        {
            // Slightly slower near start and end (natural acceleration/deceleration).
            var progress = (i + 0.5d) / stepCount;
            var edgeFactor = 1d + (0.35d * Math.Abs((progress * 2d) - 1d));
            var jitter = Math.Clamp(1d + (NextGaussian() * 0.14d), 0.65d, 1.45d);
            weights[i] = edgeFactor * jitter;
            weightSum += weights[i];
        }

        var remainingDuration = totalDurationMs;
        for (var i = 0; i < stepCount; i++)
        {
            var isFinalStep = i == stepCount - 1;
            WpfPoint point;
            if (isFinalStep)
            {
                point = targetScreenCoordinate;
            }
            else
            {
                var t = (i + 1d) / stepCount;
                // Smoothstep ease-in-out spatial progression along the Bezier curve.
                var u = t * t * (3d - (2d * t));
                var invU = 1d - u;

                var bx = (invU * invU * startScreenCoordinate.X)
                         + (2d * invU * u * controlX)
                         + (u * u * targetScreenCoordinate.X);
                var by = (invU * invU * startScreenCoordinate.Y)
                         + (2d * invU * u * controlY)
                         + (u * u * targetScreenCoordinate.Y);

                // Subtle hand tremor on intermediate points only.
                var tremorX = Math.Clamp(NextGaussian() * _parameters.TrajectoryTremorPixels, -1.5d, 1.5d);
                var tremorY = Math.Clamp(NextGaussian() * _parameters.TrajectoryTremorPixels, -1.5d, 1.5d);
                point = new WpfPoint(bx + tremorX, by + tremorY);
            }

            int delayMs;
            if (isFinalStep)
            {
                delayMs = 0;
            }
            else
            {
                var idealDelay = (int)Math.Round(totalDurationMs * (weights[i] / weightSum), MidpointRounding.AwayFromZero);
                delayMs = Math.Clamp(idealDelay, 1, Math.Max(1, remainingDuration));
                remainingDuration = Math.Max(0, remainingDuration - delayMs);
            }

            steps[i] = new CursorTrajectoryStep(point, delayMs);
        }

        return steps;
    }

    private int ComputeTrajectoryDurationMilliseconds(double distance)
    {
        // Fitts's-law-inspired logarithmic movement duration with bounded Gaussian noise.
        var baseDuration = _parameters.TrajectoryBaseDurationMs
                           + (_parameters.TrajectoryLogScaleMs * Math.Log2(1d + (distance / _parameters.TrajectoryDistanceDivisor)));
        var jitterFactor = Math.Clamp(1d + (SampleRightSkewedNormal() * 0.14d), 0.78d, 1.32d);
        var duration = (int)Math.Round(baseDuration * jitterFactor, MidpointRounding.AwayFromZero);
        return Math.Clamp(duration, _parameters.TrajectoryMinDurationMs, _parameters.TrajectoryMaxDurationMs);
    }

    private int SampleBoundedTiming(
        int baseMilliseconds,
        double meanBias,
        double stdDevRatio,
        int minMs,
        int maxMs)
    {
        var z = SampleRightSkewedNormal();
        var ratio = 1d + meanBias + (z * stdDevRatio);
        var sampled = (long)Math.Round(baseMilliseconds * ratio, MidpointRounding.AwayFromZero);
        var lower = Math.Clamp((long)minMs, 0L, int.MaxValue);
        var upper = Math.Clamp(Math.Max((long)minMs, maxMs), lower, int.MaxValue);
        return (int)Math.Clamp(sampled, lower, upper);
    }

    private double SampleRightSkewedNormal()
    {
        // Slight positive skew mirrors human reaction-time distributions (fast floor, longer tail).
        var z = NextGaussian();
        if (z > 0d)
        {
            z *= 1.18d;
        }

        return Math.Clamp(z, -2.2d, 2.6d);
    }

    private double NextGaussian()
    {
        double u1;
        double u2;
        lock (_randomSync)
        {
            u1 = 1d - _random.NextDouble();
            u2 = 1d - _random.NextDouble();
        }

        return Math.Sqrt(-2d * Math.Log(u1)) * Math.Sin(2d * Math.PI * u2);
    }

    private readonly record struct DelayJitterSpec(
        double MeanBias,
        double StdDevRatio,
        double MinRatio,
        double MaxRatio,
        int FloorMilliseconds,
        int ExtraUpperPaddingMilliseconds,
        int MaxDeltaMilliseconds);

    private sealed class ProfileParameters
    {
        public static ProfileParameters Subtle { get; } = new()
        {
            InstructionInterval = new DelayJitterSpec(0.04, 0.08, 0.85, 1.28, 15, 25, 0),
            OperationDelay = new DelayJitterSpec(0.03, 0.07, 0.85, 1.24, 15, 20, 0),
            PollInterval = new DelayJitterSpec(0.03, 0.08, 0.85, 1.26, 10, 20, 0),
            RetryDelay = new DelayJitterSpec(0.04, 0.08, 0.85, 1.28, 15, 25, 0),
            ExplicitWait = new DelayJitterSpec(0.01, 0.02, 0.96, 1.06, 10, 10, 60),
            SensitiveDelay = new DelayJitterSpec(0.02, 0.05, 0.88, 1.18, 10, 12, 18),
            MouseMoveSettleBias = 0.06,
            MouseMoveSettleStdDevRatio = 0.14,
            MouseMoveSettleMinMs = 16,
            MouseMoveSettleMaxMs = 38,
            ClickHoldBias = 0.05,
            ClickHoldStdDevRatio = 0.12,
            ClickHoldMinMs = 38,
            ClickHoldMaxMs = 74,
            ClickHoldMaxExtraMs = 24,
            DoubleClickBias = 0.04,
            DoubleClickStdDevRatio = 0.10,
            DoubleClickMinRatio = 0.85,
            DoubleClickMaxRatio = 1.30,
            KeyHoldBias = 0.08,
            KeyHoldStdDevRatio = 0.14,
            KeyHoldMinMs = 26,
            KeyHoldMaxMs = 48,
            KeyHoldMaxExtraMs = 16,
            CombinationSettleBias = 0.06,
            CombinationSettleStdDevRatio = 0.14,
            CombinationSettleMinMs = 12,
            CombinationSettleMaxMs = 26,
            ClickAreaMaxRadiusPixels = 1.5,
            TrajectoryPixelsPerStep = 95,
            TrajectoryMinSteps = 3,
            TrajectoryMaxSteps = 10,
            TrajectoryBaseDurationMs = 22,
            TrajectoryLogScaleMs = 12,
            TrajectoryDistanceDivisor = 35,
            TrajectoryMinDurationMs = 24,
            TrajectoryMaxDurationMs = 105,
            TrajectoryCurvatureRatio = 0.06,
            TrajectoryMaxCurvaturePixels = 45,
            TrajectoryTremorPixels = 0.35
        };

        public static ProfileParameters Natural { get; } = new()
        {
            InstructionInterval = new DelayJitterSpec(0.08, 0.13, 0.78, 1.46, 20, 45, 0),
            OperationDelay = new DelayJitterSpec(0.06, 0.11, 0.80, 1.38, 20, 35, 0),
            PollInterval = new DelayJitterSpec(0.07, 0.12, 0.78, 1.42, 10, 40, 0),
            RetryDelay = new DelayJitterSpec(0.08, 0.12, 0.80, 1.44, 20, 45, 0),
            ExplicitWait = new DelayJitterSpec(0.02, 0.03, 0.94, 1.10, 10, 15, 120),
            SensitiveDelay = new DelayJitterSpec(0.04, 0.08, 0.85, 1.24, 10, 18, 28),
            MouseMoveSettleBias = 0.14,
            MouseMoveSettleStdDevRatio = 0.22,
            MouseMoveSettleMinMs = 18,
            MouseMoveSettleMaxMs = 58,
            ClickHoldBias = 0.10,
            ClickHoldStdDevRatio = 0.18,
            ClickHoldMinMs = 36,
            ClickHoldMaxMs = 96,
            ClickHoldMaxExtraMs = 42,
            DoubleClickBias = 0.08,
            DoubleClickStdDevRatio = 0.16,
            DoubleClickMinRatio = 0.80,
            DoubleClickMaxRatio = 1.55,
            KeyHoldBias = 0.16,
            KeyHoldStdDevRatio = 0.22,
            KeyHoldMinMs = 24,
            KeyHoldMaxMs = 66,
            KeyHoldMaxExtraMs = 30,
            CombinationSettleBias = 0.12,
            CombinationSettleStdDevRatio = 0.20,
            CombinationSettleMinMs = 12,
            CombinationSettleMaxMs = 34,
            ClickAreaMaxRadiusPixels = 2.5,
            TrajectoryPixelsPerStep = 65,
            TrajectoryMinSteps = 4,
            TrajectoryMaxSteps = 16,
            TrajectoryBaseDurationMs = 40,
            TrajectoryLogScaleMs = 24,
            TrajectoryDistanceDivisor = 25,
            TrajectoryMinDurationMs = 45,
            TrajectoryMaxDurationMs = 210,
            TrajectoryCurvatureRatio = 0.11,
            TrajectoryMaxCurvaturePixels = 90,
            TrajectoryTremorPixels = 0.65
        };

        public DelayJitterSpec InstructionInterval { get; init; }
        public DelayJitterSpec OperationDelay { get; init; }
        public DelayJitterSpec PollInterval { get; init; }
        public DelayJitterSpec RetryDelay { get; init; }
        public DelayJitterSpec ExplicitWait { get; init; }
        public DelayJitterSpec SensitiveDelay { get; init; }

        public double MouseMoveSettleBias { get; init; }
        public double MouseMoveSettleStdDevRatio { get; init; }
        public int MouseMoveSettleMinMs { get; init; }
        public int MouseMoveSettleMaxMs { get; init; }

        public double ClickHoldBias { get; init; }
        public double ClickHoldStdDevRatio { get; init; }
        public int ClickHoldMinMs { get; init; }
        public int ClickHoldMaxMs { get; init; }
        public int ClickHoldMaxExtraMs { get; init; }

        public double DoubleClickBias { get; init; }
        public double DoubleClickStdDevRatio { get; init; }
        public double DoubleClickMinRatio { get; init; }
        public double DoubleClickMaxRatio { get; init; }

        public double KeyHoldBias { get; init; }
        public double KeyHoldStdDevRatio { get; init; }
        public int KeyHoldMinMs { get; init; }
        public int KeyHoldMaxMs { get; init; }
        public int KeyHoldMaxExtraMs { get; init; }

        public double CombinationSettleBias { get; init; }
        public double CombinationSettleStdDevRatio { get; init; }
        public int CombinationSettleMinMs { get; init; }
        public int CombinationSettleMaxMs { get; init; }

        public double ClickAreaMaxRadiusPixels { get; init; }

        public double TrajectoryPixelsPerStep { get; init; }
        public int TrajectoryMinSteps { get; init; }
        public int TrajectoryMaxSteps { get; init; }
        public double TrajectoryBaseDurationMs { get; init; }
        public double TrajectoryLogScaleMs { get; init; }
        public double TrajectoryDistanceDivisor { get; init; }
        public int TrajectoryMinDurationMs { get; init; }
        public int TrajectoryMaxDurationMs { get; init; }
        public double TrajectoryCurvatureRatio { get; init; }
        public double TrajectoryMaxCurvaturePixels { get; init; }
        public double TrajectoryTremorPixels { get; init; }

        public DelayJitterSpec GetDelaySpec(ScriptDelayKind kind) => kind switch
        {
            ScriptDelayKind.InstructionInterval => InstructionInterval,
            ScriptDelayKind.PollInterval => PollInterval,
            ScriptDelayKind.RetryDelay => RetryDelay,
            ScriptDelayKind.ExplicitWait => ExplicitWait,
            ScriptDelayKind.SensitiveDelay => SensitiveDelay,
            _ => OperationDelay
        };
    }

    private sealed class DisabledScriptHumanizationPolicy : IScriptHumanizationPolicy
    {
        public ScriptExecutionHumanizationProfile Profile => ScriptExecutionHumanizationProfile.Off;

        public bool IsEnabled => false;

        public int SampleDelayMilliseconds(int baseMilliseconds, ScriptDelayKind kind) =>
            Math.Max(0, baseMilliseconds);

        public int SampleMouseMoveSettleMilliseconds(int baseMilliseconds) =>
            Math.Max(0, baseMilliseconds);

        public int SampleClickHoldMilliseconds(int baseMilliseconds) =>
            Math.Max(0, baseMilliseconds);

        public int SampleDoubleClickIntervalMilliseconds(int baseMilliseconds) =>
            Math.Max(0, baseMilliseconds);

        public int SampleKeyPressHoldMilliseconds(int baseMilliseconds) =>
            Math.Max(0, baseMilliseconds);

        public int SampleCombinationSettleMilliseconds(int baseMilliseconds) =>
            Math.Max(0, baseMilliseconds);

        public WpfPoint ApplyClickOffset(WpfPoint scriptCoordinate, ScriptClickPrecision precision) =>
            scriptCoordinate;

        public IReadOnlyList<CursorTrajectoryStep> BuildCursorTrajectory(
            WpfPoint startScreenCoordinate,
            WpfPoint targetScreenCoordinate) =>
            [new CursorTrajectoryStep(targetScreenCoordinate, 0)];
    }
}
