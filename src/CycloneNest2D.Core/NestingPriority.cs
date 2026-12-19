namespace CycloneNest2D.Core;

public static class NestingPriority
{
    public const int Lowest = 1;
    public const int Default = 3;
    public const int Highest = 5;

    /// <summary>Compare the quantities actually placed, highest level first. A tie leaves normal scoring intact.</summary>
    public static int Compare(IEnumerable<int> candidate, IEnumerable<int> current)
    {
        Span<int> balance = stackalloc int[Highest + 1];
        balance.Clear();
        foreach (int priority in candidate) balance[priority]++;
        foreach (int priority in current) balance[priority]--;
        for (int level = Highest; level >= Lowest; level--)
            if (balance[level] != 0) return balance[level];
        return 0;
    }
}
