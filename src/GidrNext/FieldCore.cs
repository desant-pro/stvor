using System.Globalization;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace GidrNext;

public enum VerticalVelocityMethod { OnePoint06, TwoPoint02_08, ThreePoint02_06_08 }

// These are source observations. Compute never overwrites this model.
public sealed class VelocityObservation : INotifyPropertyChanged
{
    private double station, depthFraction;
    private double? velocity, turns, seconds, calibrationA, calibrationB, cosineAngleDeg;
    public double Station { get => station; set => Set(ref station, value); }
    /// <summary>Fraction of the local water depth, measured DOWN from the water surface.</summary>
    public double DepthFraction { get => depthFraction; set => Set(ref depthFraction, value); }
    public double? Velocity { get => velocity; set => Set(ref velocity, value); }
    public double? Turns { get => turns; set => Set(ref turns, value); }
    public double? Seconds { get => seconds; set => Set(ref seconds, value); }
    public double? CalibrationA { get => calibrationA; set => Set(ref calibrationA, value); }
    public double? CalibrationB { get => calibrationB; set => Set(ref calibrationB, value); }
    /// <summary>Optional angle between flow and the normal to the section; degrees.</summary>
    public double? CosineAngleDeg { get => cosineAngleDeg; set => Set(ref cosineAngleDeg, value); }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value; PropertyChanged?.Invoke(this, new(name));
    }
}

public sealed class FieldBook
{
    public Project Profile { get; set; } = new();
    public List<VelocityObservation> Observations { get; set; } = new();
    public VerticalVelocityMethod Method { get; set; } = VerticalVelocityMethod.OnePoint06;
}

public sealed record ComputedObservation(int ObservationIndex, int ProfilePointIndex, double Station,
    double DepthFraction, double? EffectiveVelocity, string Source, string? UnknownReason);
public sealed record StationVelocity(int ProfilePointIndex, double Station, double Depth,
    double? AverageVelocity, IReadOnlyList<double> MissingFractions);
public sealed record FieldResult(Project ComputedProfile, IReadOnlyList<StationVelocity> Stations,
    IReadOnlyList<ComputedObservation> Observations, SectionMetrics Metrics, string MethodDescription);

public static class FieldEngine
{
    public const string MethodSourceUrl = "https://pubs.usgs.gov/tm/tm3-a8/tm3a8.pdf";
    public const int MaxObservations = 100_000;
    public const string DischargeMethodDescription = "Q ≈ Σ Δx × (h₁v₁ + h₂v₂) / 2; трапецеидальная квадратура локального произведения глубины и средней скорости";
    public static string DescribeMethod(VerticalVelocityMethod method) => method switch
    {
        VerticalVelocityMethod.OnePoint06 => "Одна точка: Vср = v(0,6H)",
        VerticalVelocityMethod.TwoPoint02_08 => "Две точки: Vср = [v(0,2H) + v(0,8H)] / 2",
        VerticalVelocityMethod.ThreePoint02_06_08 => "Три точки: Vср = [v(0,2H) + 2v(0,6H) + v(0,8H)] / 4",
        _ => throw new ValidationException("Неизвестный метод средней скорости на вертикали.")
    };

    /// <summary>USGS TM3-A8 pp.22–23, depths from the surface. This does not certify meter
    /// suitability, depth/clearance, field procedure or equivalence with Gidr83.</summary>
    public static FieldResult Compute(FieldBook book)
    {
        if (book == null) throw new ValidationException("Полевые материалы отсутствуют.");
        ProjectValidator.Validate(book.Profile);
        if (book.Profile.Kind != "Profile") throw new ValidationException("Полевым материалам нужен поперечный профиль.");
        if(book.Profile.WaterLevel is not double waterLevel)throw new ValidationException("Задайте уровень воды для расчёта полевых измерений.");
        string description = DescribeMethod(book.Method);
        if (book.Observations == null || book.Observations.Count > MaxObservations)
            throw new ValidationException($"Допустимо до {MaxObservations} наблюдений на одну книжку.");
        var profile = JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(book.Profile))!;
        // In particular do not reuse pre-existing Profile.Velocity values as observations.
        foreach (var point in profile.Points) point.Velocity = null;
        var pointIndex = profile.Points.Select((p, i) => (p.Distance, i)).ToDictionary(p => p.Distance, p => p.i);
        var computed = new List<ComputedObservation>(book.Observations.Count);
        var grouped = new Dictionary<int, Dictionary<double, ComputedObservation>>();
        for (int i = 0; i < book.Observations.Count; i++)
        {
            var o = book.Observations[i] ?? throw new ValidationException($"Наблюдение {i + 1} отсутствует.");
            ValidateObservation(o, i);
            if (!pointIndex.TryGetValue(o.Station, out int pi))
                throw new ValidationException($"Наблюдение {i + 1}: станция {F(o.Station)} не совпадает ни с одной точкой профиля. Сначала добавьте точку профиля; автоматическая привязка не выполняется.");
            double depth = waterLevel - profile.Points[pi].Elevation;
            if (depth <= 0) throw new ValidationException($"Наблюдение {i + 1}: точка профиля находится на уровне воды или выше; скоростная вертикаль не определена.");
            var observation = Resolve(o, i, pi);
            if (!grouped.TryGetValue(pi, out var fractions)) grouped[pi] = fractions = new();
            if (!fractions.TryAdd(o.DepthFraction, observation))
                throw new ValidationException($"Станция {F(o.Station)}: повтор доли глубины {F(o.DepthFraction)}. Объединение повторных наблюдений должно быть явным.");
            computed.Add(observation);
        }
        double[] required = book.Method switch
        {
            VerticalVelocityMethod.OnePoint06 => [0.6],
            VerticalVelocityMethod.TwoPoint02_08 => [0.2, 0.8],
            _ => [0.2, 0.6, 0.8]
        };
        var stations = new List<StationVelocity>(profile.Points.Count);
        for (int pi = 0; pi < profile.Points.Count; pi++)
        {
            var point = profile.Points[pi]; double depth = Math.Max(0, waterLevel - point.Elevation);
            grouped.TryGetValue(pi, out var fractions);
            double? At(double fraction) => fractions?.GetValueOrDefault(fraction)?.EffectiveVelocity;
            var missing = required.Where(f => !At(f).HasValue).ToArray();
            double? mean = depth <= 0 || missing.Length > 0 ? null : book.Method switch
            {
                VerticalVelocityMethod.OnePoint06 => At(0.6)!.Value,
                VerticalVelocityMethod.TwoPoint02_08 => (At(0.2)!.Value + At(0.8)!.Value) / 2,
                _ => (At(0.2)!.Value + 2 * At(0.6)!.Value + At(0.8)!.Value) / 4
            };
            point.Velocity = mean;
            stations.Add(new(pi, point.Distance, depth, mean, missing));
        }
        ProjectValidator.Validate(profile);
        // Existing, explicitly approximate trapezoidal quadrature of local depth × velocity.
        // Missing required observations remain null and prevent an invented total discharge.
        var metrics = Hydraulics.Calculate(profile);
        return new(profile, stations.AsReadOnly(), computed.AsReadOnly(), metrics, description);
    }

    private static ComputedObservation Resolve(VelocityObservation o, int i, int pi)
    {
        double? velocity = o.Velocity;
        string source = velocity.HasValue ? "Введённая скорость; отсчёты и тарировка сохранены без применения" : "Не определено";
        string? reason = null;
        if (!velocity.HasValue)
        {
            if (o.Turns.HasValue && o.Seconds.HasValue && o.CalibrationA.HasValue && o.CalibrationB.HasValue)
            {
                // Multiply first: bounded a/turns cannot overflow here, and explicit a=0
                // must remain valid even when Turns/Seconds would overflow on its own.
                velocity = (o.CalibrationA.Value * o.Turns.Value) / o.Seconds.Value + o.CalibrationB.Value;
                source = "Явная линейная тарировка v = a × (обороты / секунды) + b";
            }
            else reason = "Нет введённой скорости или полного набора обороты, секунды, a, b. Коэффициенты не предполагаются.";
        }
        if (velocity.HasValue && o.CosineAngleDeg.HasValue)
        {
            velocity *= Math.Cos(o.CosineAngleDeg.Value * Math.PI / 180);
            source += "; явная поправка cos(угла к нормали створа)";
        }
        if (velocity.HasValue && (!double.IsFinite(velocity.Value) || Math.Abs(velocity.Value) > 1e9))
            throw new ValidationException($"Наблюдение {i + 1}: результат тарировки/угловой поправки выходит за допустимый числовой диапазон.");
        return new(i, pi, o.Station, o.DepthFraction, velocity, source, reason);
    }
    internal static void ValidateObservation(VelocityObservation o, int i)
    {
        void Number(double? n, string name)
        {
            if (n.HasValue && (!double.IsFinite(n.Value) || Math.Abs(n.Value) > 1e9))
                throw new ValidationException($"Наблюдение {i + 1}, {name}: требуется конечное число от −10⁹ до 10⁹.");
        }
        Number(o.Station, "станция"); Number(o.DepthFraction, "доля глубины");
        Number(o.Velocity, "скорость"); Number(o.Turns, "обороты"); Number(o.Seconds, "секунды");
        Number(o.CalibrationA, "a"); Number(o.CalibrationB, "b"); Number(o.CosineAngleDeg, "угол");
        if (o.DepthFraction < 0 || o.DepthFraction > 1) throw new ValidationException($"Наблюдение {i + 1}: доля глубины должна находиться от 0 до 1.");
        if (o.Turns < 0) throw new ValidationException($"Наблюдение {i + 1}: число оборотов не может быть отрицательным.");
        if (o.Seconds <= 0) throw new ValidationException($"Наблюдение {i + 1}: продолжительность должна быть больше нуля.");
        if (o.CosineAngleDeg < -180 || o.CosineAngleDeg > 180) throw new ValidationException($"Наблюдение {i + 1}: угол к нормали должен находиться от −180° до 180°.");
    }
    private static string F(double value) => value.ToString("G17", CultureInfo.InvariantCulture);
}

public static class ObservationCsv
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Station"] = "station", ["Дистанция"] = "station", ["Расстояние"] = "station", ["Станция"] = "station",
        ["Fraction"] = "fraction", ["DepthFraction"] = "fraction", ["Доля"] = "fraction", ["Доля глубины"] = "fraction",
        ["Velocity"] = "velocity", ["Скорость"] = "velocity",
        ["Turns"] = "turns", ["Обороты"] = "turns", ["Seconds"] = "seconds", ["Секунды"] = "seconds",
        ["A"] = "a", ["CalibrationA"] = "a", ["B"] = "b", ["CalibrationB"] = "b",
        ["Angle"] = "angle", ["CosineAngleDeg"] = "angle", ["Угол"] = "angle"
    };
    /// <summary>Required headers Station,Fraction,Velocity; Velocity may be empty. No guessed
    /// columns or default coefficients. A semicolon/tab table supports decimal commas.</summary>
    public static List<VelocityObservation> Parse(string text)
    {
        if (text == null) throw new ValidationException("Таблица наблюдений отсутствует.");
        if (text.Length > ProjectValidator.MaxFileBytes || Encoding.UTF8.GetByteCount(text) > ProjectValidator.MaxFileBytes)
            throw new ValidationException("Таблица наблюдений превышает 16 МБ.");
        text = text.TrimStart('\uFEFF');
        char separator = CsvImport.DetectSeparator(text);
        var rows = CsvImport.ReadRows(text, separator, FieldEngine.MaxObservations);
        if (rows.Count < 2) throw new ValidationException("Нужны заголовки Station;Fraction;Velocity и хотя бы одно наблюдение.");
        var indexes = new Dictionary<string, int>();
        for (int col = 0; col < rows[0].Count; col++)
        {
            if (!Names.TryGetValue(rows[0][col].Trim(), out var name)) throw new ValidationException($"Неизвестный заголовок наблюдений «{rows[0][col]}». Допустимы Station;Fraction;Velocity;Turns;Seconds;A;B;Angle.");
            if (!indexes.TryAdd(name, col)) throw new ValidationException($"Повтор заголовка наблюдений «{rows[0][col]}».");
        }
        if (!indexes.ContainsKey("station") || !indexes.ContainsKey("fraction") || !indexes.ContainsKey("velocity"))
            throw new ValidationException("Обязательны заголовки Station;Fraction;Velocity (Дистанция;Доля;Скорость). Пустая скорость остаётся неизвестной.");
        var observations = new List<VelocityObservation>(rows.Count - 1);
        for (int row = 1; row < rows.Count; row++)
        {
            if (rows[row].Count != rows[0].Count) throw new ValidationException($"Строка {row + 1}: число ячеек наблюдения не совпадает с заголовком.");
            double? Number(string name, bool required = false)
            {
                if (!indexes.TryGetValue(name, out int col) || string.IsNullOrWhiteSpace(rows[row][col]))
                {
                    if (required) throw new ValidationException($"Строка {row + 1}: отсутствует {name}.");
                    return null;
                }
                string raw = rows[row][col].Trim(); if (separator != ',') raw = raw.Replace(',', '.');
                if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !double.IsFinite(number))
                    throw new ValidationException($"Строка {row + 1}, {name}: «{raw}» не является конечным числом.");
                return number;
            }
            var o = new VelocityObservation
            {
                Station = Number("station", true)!.Value, DepthFraction = Number("fraction", true)!.Value,
                Velocity = Number("velocity"), Turns = Number("turns"), Seconds = Number("seconds"),
                CalibrationA = Number("a"), CalibrationB = Number("b"), CosineAngleDeg = Number("angle")
            };
            FieldEngine.ValidateObservation(o, row - 1);
            observations.Add(o);
        }
        return observations;
    }
}

public static class EpureDrawing
{
    // A speed vertical is a distinct observed station, including a station whose
    // readings are still blank. Survey points without observations are not panels.
    public static DrawingScene Build(FieldBook book, double horizontalVelocityMmPerMps = 65, RatingData? ratings = null)
    {
        if (!double.IsFinite(horizontalVelocityMmPerMps) || horizontalVelocityMmPerMps <= 0 || horizontalVelocityMmPerMps > 1e9)
            throw new ValidationException("Масштаб скоростей должен быть конечным положительным числом не больше 10⁹ мм/(м/с).");
        var result = FieldEngine.Compute(book);
        var groups = result.Observations.GroupBy(o => o.ProfilePointIndex).OrderBy(g => g.Key)
            .Select(g => new Vertical(result.Stations[g.Key], g.OrderBy(o => o.DepthFraction).ToArray())).ToArray();
        var e = new List<SceneEntity>();
        var profile = result.ComputedProfile;
        double water = profile.WaterLevel!.Value;
        double minX = profile.Points[0].Distance, maxX = profile.Points[^1].Distance;
        double maxDepth = Math.Max(.01, result.Stations.Max(s => s.Depth));
        double sy = Math.Max(55 / maxDepth, 1000 / profile.VerticalScale);
        double sectionTop = -45, left = 28;
        double sectionBottom = sectionTop - maxDepth * sy;
        double[] velocities = result.Observations.Where(o => o.EffectiveVelocity.HasValue).Select(o => o.EffectiveVelocity!.Value).ToArray();
        var vGrid = AxisGrid.Horizontal(velocities.Length == 0 ? 0 : velocities.Min(), velocities.Length == 0 ? 1 : velocities.Max());
        double speedWidth = vGrid.Span * horizontalVelocityMmPerMps;
        double width = Math.Max(Math.Max(280, (maxX - minX) * 1000 / profile.HorizontalScale), (speedWidth + 32) * 3 + 28);
        double sx = width / (maxX - minX), columnWidth = (width - 28) / 3;
        double sheetWidth = width;
        string F(double n, HydroQuantity q = HydroQuantity.General) => HydroNumbers.Format(n, q, CultureInfo.InvariantCulture);
        void Text(double x, double y, string text, double h = 2.5, string layer = "EPURE_TEXT", double rotation = 0, bool right = false)
            => e.Add(new SceneText(new(x, y), text, h, layer, 7, rotation) { RightAligned = right });
        void Line(double x1, double y1, double x2, double y2, string layer = "EPURE_FRAME", int color = 7)
            => e.Add(new SceneLine(new(x1, y1), new(x2, y2), layer, color));
        void Poly(IReadOnlyList<ScenePoint> points, string layer, int color = 5, bool fill = false)
        {
            if (fill)
            {
                var polygon = new List<ScenePoint>();
                foreach (var p in points) if (polygon.Count == 0 || polygon[^1] != p) polygon.Add(p);
                if (polygon.Count > 1 && polygon[0] == polygon[^1]) polygon.RemoveAt(polygon.Count - 1);
                if (polygon.Count < 3) return;
                double area = 0;
                for (int i = 0; i < polygon.Count; i++)
                { var a = polygon[i]; var b = polygon[(i + 1) % polygon.Count]; area += a.X * b.Y - b.X * a.Y; }
                if (Math.Abs(area) < 1e-12) return;
                points = polygon;
            }
            if (points.Count > 1) e.Add(new ScenePolyline(points, layer, color, fill) { Filled = fill });
        }
        // Split at zero crossings so reverse-flow fills have simple hatch boundaries.
        void Shade(IReadOnlyList<ScenePoint> curve, double baseline, bool vertical)
        {
            var run = new List<ScenePoint>();
            double Value(ScenePoint p) => (vertical ? p.X : p.Y) - baseline;
            ScenePoint Base(ScenePoint p) => vertical ? new(baseline, p.Y) : new(p.X, baseline);
            void Flush()
            {
                if (run.Count > 1) Poly(new[] { Base(run[0]) }.Concat(run).Append(Base(run[^1])).ToArray(), "EPURE_FILL", 254, true);
                run.Clear();
            }
            foreach (var point in curve)
            {
                if (run.Count > 0 && Value(run[^1]) * Value(point) < 0)
                {
                    var a = run[^1]; double t = Value(a) / (Value(a) - Value(point));
                    var crossing = new ScenePoint(a.X + t * (point.X - a.X), a.Y + t * (point.Y - a.Y));
                    run.Add(crossing); Flush(); run.Add(crossing);
                }
                run.Add(point);
                if (Value(point) == 0) { Flush(); run.Add(point); }
            }
            Flush();
        }
        void Marker(ScenePoint p, string layer)
            => Poly(Enumerable.Range(0, 20).Select(i => new ScenePoint(p.X + .85 * Math.Cos(i * Math.PI / 10), p.Y + .85 * Math.Sin(i * Math.PI / 10))).ToArray(), layer, 5, true);
        void Wrapped(double x, ref double y, string text, double span, double h = 2.3)
        { foreach (var line in DrawingText.Wrap(text, span, h)) { Text(x, y, line, h, "EPURE_MUTED"); y -= h * 1.8; } }
        ScenePoint Section(double station, double depth) => new(left + (station - minX) * sx, sectionTop - depth * sy);
        void DepthTicks(double x, double top, double bottomDepth, double plotWidth, double depthScale, string axisLayer, string label = "Глубина от поверхности, м")
        {
            Line(x, top, x, top - bottomDepth * depthScale, axisLayer);
            foreach (double d in AxisGrid.Create(0, bottomDepth, 5).Values.Where(d => d >= 0 && d <= bottomDepth))
            {
                double y = top - d * depthScale;
                Line(x, y, x + plotWidth, y, "GRID", 8);
                Line(x - 1, y, x, y);
                Text(x - 2, y - .8, F(d, HydroQuantity.Depth), 2.2, right: true);
            }
            Text(x - 17, top - bottomDepth * depthScale / 2 - label.Length * 2.6 * .28, label, 2.6, rotation: 90);
        }
        void DistanceTicks(double x, double bottom, double plotWidth, double scale, int intervals = 8)
        {
            Line(x, bottom, x + plotWidth, bottom);
            foreach (double station in AxisGrid.Create(minX, maxX, intervals).Values.Where(v => v >= minX && v <= maxX))
            {
                double px = x + (station - minX) * scale;
                Line(px, bottom, px, bottom - 1);
                Text(px - 2, bottom - 5, F(station), 2.2);
            }
            Text(x + plotWidth / 2 - (intervals == 8 ? 35 : 19), bottom - 12, intervals == 8 ? "Расстояние от начала створа, м" : "Расстояние, м", 2.7);
        }

        Text(0, 0, "СКОРОСТНЫЕ ЭПЮРЫ В ГИДРОМЕТРИЧЕСКОМ СТВОРЕ", 4.2);
        double metaY = -8;
        Wrapped(0, ref metaY, string.Join("  |  ", new[] { profile.River, profile.Title, profile.Date }.Where(s => !string.IsNullOrWhiteSpace(s))), sheetWidth);
        Text(0, metaY - 1, $"УВ {HydroNumbers.Level(water, CultureInfo.InvariantCulture)} м БС 77 г.  |  Скоростных вертикалей: {groups.Length}", 2.5, "WATER_LEVEL_TEXT");
        double dividerY = Math.Min(-24, metaY - 9);
        sectionTop = dividerY - 21; sectionBottom = sectionTop - maxDepth * sy;
        Line(0, dividerY, left + sheetWidth, dividerY, "EPURE_GUIDES", 8);
        Text(0, dividerY - 8, "А. Живое сечение и линии равных скоростей (изотахи)", 3.4);
        // Plot the actual measured bed, including dry banks. Each wet profile
        // segment is a separate trapezoid, so fills never cross an island.
        foreach (var s in Hydraulics.WetSegments(profile))
            Poly([Section(s.X1, 0), Section(s.X2, 0), Section(s.X2, water - s.Z2), Section(s.X1, water - s.Z1)], "EPURE_FILL", 254, true);
        DepthTicks(left, sectionTop, maxDepth, width, sy, "EPURE_FRAME");
        foreach (double station in AxisGrid.Create(minX, maxX, 8).Values.Where(v => v >= minX && v <= maxX))
        { var p = Section(station, 0); Line(p.X, sectionTop, p.X, sectionBottom, "GRID", 8); }
        var bedRun = new List<ScenePoint>();
        foreach (var s in Hydraulics.WetSegments(profile))
        {
            var a = Section(s.X1, water - s.Z1); var b = Section(s.X2, water - s.Z2);
            if (bedRun.Count > 0 && bedRun[^1] != a) { Poly(bedRun.ToArray(), "BED", 7); bedRun.Clear(); }
            if (bedRun.Count == 0) bedRun.Add(a);
            bedRun.Add(b);
        }
        Poly(bedRun.ToArray(), "BED", 7);
        foreach (var s in Hydraulics.WetSegments(profile))
        { var a = Section(s.X1, 0); var b = Section(s.X2, 0); Line(a.X, a.Y, b.X, b.Y, "WATER", 5); }
        Text(left + 3, sectionTop - 6, "Урез воды", 2.5, "EPURE_MUTED");
        Text(left + width - 10, sectionBottom + 3, "Дно", 2.5, "EPURE_MUTED");
        for (int i = 0; i < groups.Length; i++)
        {
            var s = groups[i].Station; var p = Section(s.Station, 0);
            Line(p.X, sectionTop, p.X, sectionTop - s.Depth * sy, "EPURE_GUIDES", 8);
            Text(p.X - 4, sectionTop + 4 + (i % 2) * 4, $"СВ-{i + 1}", 2.7);
        }
        var contours = Isotachs(result, groups);
        foreach (var contour in contours.Segments) Poly(contour.Points.Select(p => Section(p.X, p.Y)).ToArray(), "ISOTACHS");
        // One label per level, on the longest segment (short labels do not cover measurements).
        foreach (var level in contours.Segments.GroupBy(c => c.Velocity))
        {
            var longest = level.MaxBy(c => Math.Abs(c.Points[1].X - c.Points[0].X) * sx + Math.Abs(c.Points[1].Y - c.Points[0].Y) * sy)!;
            var a = Section(longest.Points[0].X, longest.Points[0].Y); var b = Section(longest.Points[1].X, longest.Points[1].Y);
            Text((a.X + b.X) / 2 + 1, (a.Y + b.Y) / 2 + 1.5, F(level.Key, HydroQuantity.Velocity), 2.5, "ISOTACH_LABEL");
        }
        Text(left + width + 7, sectionBottom + 10, "Изотахи, м/с", 2.5, "EPURE_MUTED", 90);
        DistanceTicks(left, sectionBottom, width, sx);
        double statusY = sectionBottom - 20;
        Wrapped(left, ref statusY, contours.Message, width);
        double rowTop = statusY - 13;

        void Panel(int i, double x, double top)
        {
            var vertical = groups[i]; var station = vertical.Station;
            double plotLeft = x + 23, surface = top - 17, plotDepth = station.Depth * sy;
            double origin = plotLeft - vGrid.Minimum * horizontalVelocityMmPerMps;
            Text(x, top, $"Б. Эпюра скоростей на вертикали СВ-{i + 1}", 2.7);
            Text(x, top - 7, $"Ст. {F(station.Station)} м; h = {F(station.Depth, HydroQuantity.Depth)} м; Vср = " +
                (station.AverageVelocity is double mean ? F(mean, HydroQuantity.Velocity) + " м/с" : "не определена"), 2.2, "EPURE_MUTED");
            DepthTicks(plotLeft, surface, station.Depth, speedWidth, sy, origin == plotLeft ? "EPURE_AXES" : "EPURE_FRAME", "Глубина, м");
            if (origin != plotLeft) Line(origin, surface, origin, surface - plotDepth, "EPURE_AXES");
            Line(plotLeft, surface, plotLeft + speedWidth, surface, "WATER", 5);
            Line(plotLeft, surface - plotDepth, plotLeft + speedWidth, surface - plotDepth, "EPURE_BED", 7);
            Line(plotLeft, surface - plotDepth - 2, plotLeft + speedWidth, surface - plotDepth - 2);
            foreach (double v in vGrid.Values)
            {
                double px = origin + v * horizontalVelocityMmPerMps;
                Line(px, surface, px, surface - plotDepth, "GRID", 8);
                Line(px, surface - plotDepth - 2, px, surface - plotDepth - 3);
                Text(px - 2, surface - plotDepth - 7, F(v, HydroQuantity.Velocity), 2.1);
            }
            Text(plotLeft + speedWidth / 2 - 25, surface - plotDepth - 14, "Местная скорость, м/с", 2.6);
            double lastLabelY = surface + 10;
            foreach (var obs in vertical.Observations)
            {
                double y = surface - obs.DepthFraction * plotDepth;
                Line(plotLeft, y, plotLeft + speedWidth, y, "EPURE_GUIDES", 8);
                if ((surface - y >= 3 || obs.DepthFraction == 0) && lastLabelY - y >= 3.5)
                {
                    Text(plotLeft + 2, y + 1, obs.DepthFraction == 0 ? "пов." : obs.DepthFraction == 1 ? "дно" : obs.DepthFraction.ToString("0.###", CultureInfo.InvariantCulture) + "h", 2, "EPURE_MUTED");
                    lastLabelY = y;
                }
            }
            var run = new List<ScenePoint>();
            void Flush()
            {
                if (run.Count > 1)
                {
                    var curve = profile.SmoothCurves ? CurveSmoothing.Interpolate(run) : run.ToArray();
                    Poly(curve, "EPURE");
                    Shade(curve, origin, true);
                }
                run.Clear();
            }
            foreach (var obs in vertical.Observations)
            {
                if (obs.EffectiveVelocity is not double v) { Flush(); continue; }
                var p = new ScenePoint(origin + v * horizontalVelocityMmPerMps, surface - obs.DepthFraction * plotDepth);
                run.Add(p); Marker(p, "EPURE_POINTS");
            }
            Flush();
            if (!vertical.Observations.Any(o => o.EffectiveVelocity.HasValue))
                Text(plotLeft + 3, surface - plotDepth / 2, "Нет измеренных скоростей", 2.3, "EPURE_MUTED");
        }
        void Mean(double x, double top)
        {
            double plotLeft = x + 23, plotWidth = columnWidth - 23, plotTop = top - 17;
            double height = maxDepth * sy;
            var means = groups.Select(g => g.Station.AverageVelocity).Where(v => v.HasValue).Select(v => v!.Value).ToArray();
            var grid = AxisGrid.Horizontal(means.Length == 0 ? 0 : means.Min(), means.Length == 0 ? 1 : means.Max());
            double vs = height / grid.Span, ds = plotWidth / (maxX - minX), bottom = plotTop - height;
            ScenePoint P(StationVelocity s) => new(plotLeft + (s.Station - minX) * ds, bottom + (s.AverageVelocity!.Value - grid.Minimum) * vs);
            double zero = bottom - grid.Minimum * vs;
            Text(x, top, "В. Средние скорости по ширине", 2.7);
            Text(x, top - 7, "Точки — средние скорости на СВ", 2.2, "EPURE_MUTED");
            Line(plotLeft, bottom, plotLeft, plotTop);
            foreach (double v in grid.Values)
            {
                double y = bottom + (v - grid.Minimum) * vs;
                Line(plotLeft, y, plotLeft + plotWidth, y, "GRID", 8);
                Line(plotLeft - 1, y, plotLeft, y); Text(plotLeft - 2, y - .8, F(v, HydroQuantity.Velocity), 2.2, right: true);
            }
            Text(x + 7, bottom + height / 2 - 14, "Средняя скорость, м/с", 2.6, rotation: 90);
            DistanceTicks(plotLeft, bottom, plotWidth, ds, 4);
            var run = new List<ScenePoint>();
            void Flush()
            {
                if (run.Count > 1)
                {
                    var curve = profile.SmoothCurves ? CurveSmoothing.Interpolate(run.Select(p => new ScenePoint(p.Y, p.X)).ToArray()).Select(p => new ScenePoint(p.Y, p.X)).ToArray() : run.ToArray();
                    Poly(curve, "MEAN_VELOCITY");
                    Shade(curve, zero, false);
                }
                run.Clear();
            }
            for (int i = 0; i < groups.Length; i++)
            {
                var station = groups[i].Station;
                // A dry survey point also separates two independent water bodies.
                if (i > 0 && result.Stations.Skip(groups[i - 1].Station.ProfilePointIndex + 1).Take(station.ProfilePointIndex - groups[i - 1].Station.ProfilePointIndex - 1).Any(s => s.Depth <= 0)) Flush();
                if (!station.AverageVelocity.HasValue) { Flush(); continue; }
                var p = P(station); run.Add(p); Marker(p, "MEAN_POINTS");
                Text(p.X - 3, p.Y + 3 + (i % 2) * 3, $"СВ-{i + 1}", 2.1, "EPURE_MUTED");
            }
            Flush();
            if (means.Length == 0) Text(plotLeft + 3, bottom + height / 2, "Средние скорости не определены", 2.3, "EPURE_MUTED");
        }
        Mean(left + (columnWidth + 14) * 2, rowTop);
        if (groups.Length > 0) Panel(0, left, rowTop);
        else Text(left, rowTop - 15, "Наблюдения скоростей отсутствуют; эпюры не построены.");
        if (groups.Length > 1) Panel(1, left + columnWidth + 14, rowTop);
        double firstDepth = maxDepth * sy;
        double nextTop = rowTop - firstDepth - 54;
        double lowest = rowTop - firstDepth - 40;
        for (int i = 2; i < groups.Length; i += 3)
        {
            double rowDepth = 0;
            for (int column = 0; column < 3 && i + column < groups.Length; column++)
            {
                Panel(i + column, left + (columnWidth + 14) * column, nextTop);
                rowDepth = Math.Max(rowDepth, groups[i + column].Station.Depth * sy);
            }
            lowest = nextTop - rowDepth - 40; nextTop = lowest - 14;
        }
        double noteY = lowest - 5;
        Wrapped(0, ref noteY, "Эпюры: точки — измеренные скорости; линии соединяют соседние известные наблюдения. " +
            "К поверхности, дну и берегам скорости не экстраполируются. Пропуски разрывают кривые; неизвестные средние скорости не заменяются нулями.", sheetWidth + left);
        Wrapped(0, ref noteY, $"Масштаб скоростей эпюр: {F(horizontalVelocityMmPerMps)} мм/(м/с). " +
            $"Глубина: 1:{F(1000 / sy)}; расстояние на сечении: 1:{F(1000 / sx)}. " + (profile.SmoothCurves ? "Эпюры и средние скорости сглажены через исходные точки." : "Кривые соединены отрезками."), sheetWidth + left);
        Wrapped(0, ref noteY, result.MethodDescription, sheetWidth + left);
        Line(0, noteY - 2, left + sheetWidth, noteY - 2, "EPURE_GUIDES", 8);
        return Bounds(e);
    }

    sealed record Vertical(StationVelocity Station, ComputedObservation[] Observations);
    sealed record Contour(double Velocity, ScenePoint[] Points);
    sealed record ContourResult(List<Contour> Segments, string Message);
    readonly record struct Sample(double X, double Depth, double Velocity);

    // Linear interpolation on a triangulated strip in relative depth. Each strip
    // follows ALL surveyed bed vertices. Missing readings and dry islands break it.
    static ContourResult Isotachs(FieldResult result, Vertical[] groups)
    {
        var segments = new List<Contour>();
        var values = result.Observations.Where(o => o.EffectiveVelocity.HasValue).Select(o => o.EffectiveVelocity!.Value).ToArray();
        string absent = "Изотахи не построены: нужны соседние скоростные вертикали с измерениями на нескольких глубинах и изменением скорости.";
        if (values.Length < 4 || values.Min() == values.Max()) return new(segments, absent);
        double lo = values.Min(), hi = values.Max();
        var levels = AxisGrid.Create(lo, hi, 5).Values.Where(v => v > lo && v < hi).ToArray();
        int cells = 0;
        double? At(ComputedObservation[] obs, double f)
        {
            int index = Array.BinarySearch(obs, new ComputedObservation(0, 0, 0, f, null, "", null), FractionComparer.Instance);
            if (index >= 0) return obs[index].EffectiveVelocity;
            index = ~index;
            if (index == 0 || index == obs.Length) return null;
            var a = obs[index - 1]; var b = obs[index];
            return a.EffectiveVelocity.HasValue && b.EffectiveVelocity.HasValue
                ? a.EffectiveVelocity.Value + (b.EffectiveVelocity.Value - a.EffectiveVelocity.Value) * ((f - a.DepthFraction) / (b.DepthFraction - a.DepthFraction)) : null;
        }
        void Triangle(Sample a, Sample b, Sample c)
        {
            foreach (double level in levels)
            {
                var hits = new List<ScenePoint>(3);
                void Edge(Sample p, Sample q)
                {
                    if ((p.Velocity < level) == (q.Velocity < level)) return;
                    double t = (level - p.Velocity) / (q.Velocity - p.Velocity);
                    var hit = new ScenePoint(p.X + t * (q.X - p.X), p.Depth + t * (q.Depth - p.Depth));
                    if (!hits.Contains(hit)) hits.Add(hit);
                }
                Edge(a, b); Edge(b, c); Edge(c, a);
                if (hits.Count == 2 && hits[0] != hits[1]) segments.Add(new(level, hits.ToArray()));
            }
        }
        for (int i = 1; i < groups.Length; i++)
        {
            var a = groups[i - 1]; var b = groups[i];
            var stations = result.Stations.Skip(a.Station.ProfilePointIndex).Take(b.Station.ProfilePointIndex - a.Station.ProfilePointIndex + 1).ToArray();
            if (stations.Any(s => s.Depth <= 0)) continue;
            var fractions = a.Observations.Concat(b.Observations).Select(o => o.DepthFraction).Distinct().Order().ToArray();
            for (int j = 1; j < fractions.Length; j++)
            {
                double f0 = fractions[j - 1], f1 = fractions[j];
                double? a0 = At(a.Observations, f0), a1 = At(a.Observations, f1), b0 = At(b.Observations, f0), b1 = At(b.Observations, f1);
                if (!a0.HasValue || !a1.HasValue || !b0.HasValue || !b1.HasValue) continue;
                // A missing sample at an endpoint has already invalidated the cell;
                // union fractions ensure that no missing sample lies inside it.
                for (int k = 1; k < stations.Length; k++)
                {
                    if (++cells > 100_000) return new(new(), "Изотахи не построены: превышен предел 100 000 ячеек интерполяции. Эпюры показаны полностью.");
                    Sample P(StationVelocity s, double f, double va, double vb)
                    {
                        double t = (s.Station - a.Station.Station) / (b.Station.Station - a.Station.Station);
                        return new(s.Station, f * s.Depth, va + t * (vb - va));
                    }
                    var p = P(stations[k - 1], f0, a0.Value, b0.Value); var q = P(stations[k], f0, a0.Value, b0.Value);
                    var r = P(stations[k], f1, a1.Value, b1.Value); var s = P(stations[k - 1], f1, a1.Value, b1.Value);
                    Triangle(p, q, r); Triangle(p, r, s);
                }
            }
        }
        return new(segments, segments.Count == 0 ? absent : "Изотахи, м/с: линейная интерполяция между соседними СВ по долям глубины, только в области известных измерений.");
    }
    sealed class FractionComparer : IComparer<ComputedObservation>
    {
        public static readonly FractionComparer Instance = new();
        public int Compare(ComputedObservation? a, ComputedObservation? b) => a!.DepthFraction.CompareTo(b!.DepthFraction);
    }
    static DrawingScene Bounds(List<SceneEntity> entities)
    {
        double minX = 0, minY = 0, maxX = 0, maxY = 0;
        void Include(ScenePoint p)
        {
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y)) throw new ValidationException("Геометрия эпюр выходит за конечный числовой диапазон.");
            minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y); maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y);
        }
        foreach (var entity in entities)
            switch (entity)
            {
                case SceneLine l: Include(l.Start); Include(l.End); break;
                case ScenePolyline p: foreach (var point in p.Points) Include(point); break;
                case SceneText t:
                    Include(t.Position);
                    double length = t.Text.Length * t.Height * .65;
                    if (t.Rotation == 90) { Include(new(t.Position.X - t.Height * 1.3, t.Position.Y + length)); }
                    else Include(new(t.Position.X + (t.RightAligned ? -length : length), t.Position.Y + t.Height * 1.3));
                    break;
            }
        return new(entities.AsReadOnly(), new(minX - 8, minY - 8, maxX + 8, maxY + 8));
    }
}
