using System.Diagnostics;

namespace CycloneNest2D.UI;

public static partial class CamOptimizer
{
    private static int[] Anneal(int[] initial, Stop[] stops, Func<int[], bool> allows,
        Stopwatch clock, TimeSpan budget, CancellationToken token)
    {
        if (initial.Length < 2) return initial;
        var random = new Random(6143);
        var current = initial.ToArray();
        var best = current.ToArray();
        double cost = Proxy(current, stops), bestCost = cost;
        double scale = Math.Max(0.001, cost / current.Length);
        const int iterations = 24000;
        for (int step = 0; step < iterations && clock.Elapsed < budget; step++)
        {
            if ((step & 63) == 0) token.ThrowIfCancellationRequested();
            int i = random.Next(current.Length), j = random.Next(current.Length);
            if (i == j) continue;
            var candidate = current.ToArray();
            switch (step % 3)
            {
                case 0:
                    if (i > j) (i, j) = (j, i);
                    Array.Reverse(candidate, i, j - i + 1);
                    break;
                case 1:
                    (candidate[i], candidate[j]) = (candidate[j], candidate[i]);
                    break;
                default:
                    int item = candidate[i];
                    if (i < j) Array.Copy(candidate, i + 1, candidate, i, j - i);
                    else Array.Copy(candidate, j, candidate, j + 1, i - j);
                    candidate[j] = item;
                    break;
            }
            double value = Proxy(candidate, stops);
            double temperature = scale * Math.Pow(0.001, (double)step / iterations);
            if (value > cost && random.NextDouble() >= Math.Exp((cost - value) / temperature)) continue;
            if (!allows(candidate)) continue;
            (current, cost) = (candidate, value);
            if (cost < bestCost - Eps)
            {
                best = current.ToArray();
                bestCost = cost;
            }
        }
        token.ThrowIfCancellationRequested();
        return best;
    }
}
