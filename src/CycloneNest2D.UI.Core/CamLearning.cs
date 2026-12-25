using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace CycloneNest2D.UI;

public sealed record CamLearningScope(string Machine, string Material, double Thickness, string Technology)
{
    public static CamLearningScope Create(string machine, string material, double thickness, string technology) =>
        new(machine.Trim().ToUpperInvariant(), material.Trim().ToUpperInvariant(), thickness, technology);

    [JsonIgnore]
    public bool IsValid => !string.IsNullOrWhiteSpace(Machine) && Machine.Length <= 100 &&
        !string.IsNullOrWhiteSpace(Material) && Material.Length <= 100 &&
        double.IsFinite(Thickness) && Thickness > 0 &&
        !string.IsNullOrWhiteSpace(Technology) && Technology.Length <= 100;
}

public sealed record CamObservation(string Layout, CamLearningScope Scope, CamRouteMetrics Metrics,
    double Seconds, DateTimeOffset RecordedAt)
{
    [JsonIgnore]
    public bool IsValid => !string.IsNullOrWhiteSpace(Layout) && Layout.Length <= 128 && Scope?.IsValid == true &&
        CamLearning.ValidMetrics(Metrics) && double.IsFinite(Seconds) && Seconds is > 0 and <= 604800;
}

/// <summary>A nonnegative, regularized linear model of measured seconds.</summary>
public sealed class CamTimeModel
{
    private readonly double[] _mean, _scale, _weights, _min, _max;
    private readonly double _seconds;
    internal CamTimeModel(double[] mean, double[] scale, double[] weights, double seconds, double[] min, double[] max) =>
        (_mean, _scale, _weights, _seconds, _min, _max) = (mean, scale, weights, seconds, min, max);

    public bool Supports(CamRouteMetrics metrics)
    {
        if (!CamLearning.ValidMetrics(metrics)) return false;
        var x = CamLearning.Features(metrics);
        return Enumerable.Range(0, x.Length).All(i =>
        {
            double tolerance = Math.Max(1e-6, (_max[i] - _min[i]) * 0.1);
            return x[i] >= _min[i] - tolerance && x[i] <= _max[i] + tolerance;
        });
    }

    public double Predict(CamRouteMetrics metrics)
    {
        if (!CamLearning.ValidMetrics(metrics)) return double.NaN;
        double[] x = CamLearning.Features(metrics);
        return _seconds + Enumerable.Range(0, x.Length).Sum(i => _weights[i] * (x[i] - _mean[i]) / _scale[i]);
    }
}

public sealed record CamLearningAssessment(int Samples, int Layouts, double? ModelMae,
    double? BaselineMae, CamTimeModel? Model, string Message);

public static class CamLearning
{
    internal static bool ValidMetrics(CamRouteMetrics? m) => m != null &&
        double.IsFinite(m.Travel) && m.Travel is >= 0 and <= 1e12 &&
        double.IsFinite(m.Cutting) && m.Cutting is >= 0 and <= 1e12 && m.Pierces >= 0;
    internal static double[] Features(CamRouteMetrics m) => [m.Travel, m.Cutting, m.Pierces];

    // Split by layout, so repeated runs of one sheet never leak into its validation fold.
    private static int Fold(string layout) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(layout))[0] % 5;

    public static CamLearningAssessment Assess(CamLearningScope scope, IEnumerable<CamObservation> observations)
    {
        var rows = observations.Where(o => o.IsValid && o.Scope == scope).ToArray();
        int layouts = rows.Select(o => o.Layout).Distinct(StringComparer.Ordinal).Count();
        CamLearningAssessment Pending(string message, double? mae = null, double? baseline = null) =>
            new(rows.Length, layouts, mae, baseline, null, message);
        if (!scope.IsValid || rows.Length < 12 || layouts < 6 ||
            rows.Select(o => o.Metrics).Distinct().Count() < 4)
            return Pending("Cần ít nhất 12 lần chạy trên 6 mẫu khác nhau và đủ biến thiên đường chạy.");
        double error = 0, baseline = 0;
        int tested = 0;
        foreach (int fold in rows.Select(o => Fold(o.Layout)).Distinct())
        {
            var train = rows.Where(o => Fold(o.Layout) != fold).ToArray();
            var test = rows.Where(o => Fold(o.Layout) == fold).ToArray();
            if (train.Select(o => o.Layout).Distinct().Count() < 3)
                return Pending("Chưa đủ mẫu độc lập để kiểm chứng mô hình.");
            var model = Fit(train);
            double mean = train.Average(o => o.Seconds);
            foreach (var row in test)
            {
                double prediction = model.Predict(row.Metrics);
                if (!double.IsFinite(prediction) || prediction <= 0)
                    return Pending("Mô hình chưa dự đoán được thời gian hợp lệ.");
                error += Math.Abs(prediction - row.Seconds);
                baseline += Math.Abs(mean - row.Seconds);
                tested++;
            }
        }
        error /= tested;
        baseline /= tested;
        if (baseline <= 1e-9 || error > baseline * 0.9)
            return Pending("Mô hình chưa vượt mức dự đoán trung bình trên các mẫu kiểm chứng.", error, baseline);
        return new(rows.Length, layouts, error, baseline, Fit(rows), "Đủ điều kiện đưa ra gợi ý để xem xét.");
    }

    // Coordinate descent on standardized ridge regression, with nonnegative slopes.
    private static CamTimeModel Fit(CamObservation[] rows)
    {
        const int d = 3;
        double[] mean = new double[d], scale = new double[d], weights = new double[d];
        double seconds = rows.Average(o => o.Seconds);
        var x = rows.Select(o => Features(o.Metrics)).ToArray();
        var min = Enumerable.Range(0, d).Select(j => x.Min(row => row[j])).ToArray();
        var max = Enumerable.Range(0, d).Select(j => x.Max(row => row[j])).ToArray();
        for (int j = 0; j < d; j++)
        {
            mean[j] = x.Average(row => row[j]);
            scale[j] = Math.Sqrt(x.Average(row => Math.Pow(row[j] - mean[j], 2)));
            if (scale[j] < 1e-9) scale[j] = 1;
            foreach (var row in x) row[j] = (row[j] - mean[j]) / scale[j];
        }
        double[,] gram = new double[d, d];
        double[] target = new double[d];
        for (int i = 0; i < rows.Length; i++)
            for (int j = 0; j < d; j++)
            {
                target[j] += x[i][j] * (rows[i].Seconds - seconds);
                for (int k = 0; k < d; k++) gram[j, k] += x[i][j] * x[i][k];
            }
        for (int iteration = 0; iteration < 200; iteration++)
            for (int j = 0; j < d; j++)
            {
                double residual = target[j];
                for (int k = 0; k < d; k++) if (k != j) residual -= gram[j, k] * weights[k];
                weights[j] = Math.Max(0, residual / (gram[j, j] + 1));
            }
        return new(mean, scale, weights, seconds, min, max);
    }

    public static bool IsWorthSuggesting(CamLearningAssessment assessment, CamRouteMetrics current,
        CamRouteMetrics candidate, out double currentSeconds, out double candidateSeconds)
    {
        if (assessment.Model is not { } model || !model.Supports(current) || !model.Supports(candidate))
        {
            currentSeconds = candidateSeconds = double.NaN;
            return false;
        }
        currentSeconds = model.Predict(current);
        candidateSeconds = model.Predict(candidate);
        if (!double.IsFinite(currentSeconds) || !double.IsFinite(candidateSeconds) ||
            currentSeconds <= 0 || candidateSeconds <= 0 || assessment.ModelMae is not { } mae) return false;
        return currentSeconds - candidateSeconds > Math.Max(mae, currentSeconds * 0.05);
    }
}
