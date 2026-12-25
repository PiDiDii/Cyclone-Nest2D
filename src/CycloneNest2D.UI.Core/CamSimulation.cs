namespace CycloneNest2D.UI;

/// <summary>Geometric playback. Distance is measured in mm, independent of any machine feed rate.</summary>
public sealed class CamSimulation
{
    private readonly double[] _ends;
    private readonly int[] _steps;
    public IReadOnlyList<CamMove> Moves { get; }
    public double Length => _ends.Length == 0 ? 0 : _ends[^1];
    public double TravelLength { get; }
    public double SharedLength { get; }
    public double JointLength { get; }
    public double MarkLength { get; }
    public double CutLength => Length - TravelLength - JointLength - MarkLength;
    public int Index { get; private set; }
    public double Progress { get; private set; }
    public (double X, double Y) Position { get; private set; }
    public CamMove? Current => Moves.Count > 0 ? Moves[Index] : null;

    public CamSimulation(IReadOnlyList<CamMove> moves)
    {
        Moves = moves;
        _ends = new double[moves.Count];
        var steps = new List<int>();
        for (int i = 0; i < moves.Count; i++)
        {
            var move = moves[i];
            if (!double.IsFinite(move.Length) || move.Length <= 0)
                throw new InvalidDataException("Đường mô phỏng có đoạn không hợp lệ.");
            _ends[i] = (i == 0 ? 0 : _ends[i - 1]) + move.Length;
            if (i == 0 || move.Kind != moves[i - 1].Kind || move.PathId != moves[i - 1].PathId)
                steps.Add(i);
            switch (move.Kind)
            {
                case CamMotion.Travel: TravelLength += move.Length; break;
                case CamMotion.Joint: JointLength += move.Length; break;
                case CamMotion.Mark: MarkLength += move.Length; break;
                case CamMotion.Shared: SharedLength += move.Length; break;
            }
        }
        _steps = steps.ToArray();
        Seek(0);
    }

    public void Seek(double progress)
    {
        if (!double.IsFinite(progress) || Moves.Count == 0) return;
        Progress = Math.Clamp(progress, 0, 1);
        double distance = Length * Progress;
        int found = Array.BinarySearch(_ends, distance);
        Index = Math.Min(found < 0 ? ~found : found + 1, Moves.Count - 1);
        var move = Moves[Index];
        double t = Math.Clamp((distance - Start(Index)) / move.Length, 0, 1);
        Position = Progress == 1 ? move.To : (move.From.X + (move.To.X - move.From.X) * t,
                                             move.From.Y + (move.To.Y - move.From.Y) * t);
    }

    private double Start(int index) => index == 0 ? 0 : _ends[index - 1];

    // Step over one action (e.g. a complete sampled arc), not one chord.
    public void Step(bool forward)
    {
        if (Moves.Count == 0) return;
        int found = Array.BinarySearch(_steps, Index);
        int action = found < 0 ? ~found - 1 : found;
        if (forward) action++;
        else if (Progress * Length <= Start(_steps[action]) + 1e-7) action--;
        if (action < 0 || action >= _steps.Length) { Seek(forward ? 1 : 0); return; }
        Index = _steps[action];
        Progress = Start(Index) / Length;
        Position = Moves[Index].From;
    }
}
