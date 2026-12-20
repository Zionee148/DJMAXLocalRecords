// 점수 규칙 검사. Python 의 detector\score_rules.py 를 그대로 옮긴 것이다 (같은 입력에 같은 답이 나와야 한다).
//
// DJMAX RESPECT V 의 점수는 노트마다 판정 100/90/.../10/1/0 % 가 더해진 누적 합 m 으로 정해진다.
//
//     score = floor(m * 1,000,000 / (notes * 100))
//
// 읽은 값이 이 규칙에 맞는지 "검사"만 한다. 값을 추정해서 만들어 내지 않는다.
namespace DjmaxScore;

public static class ScoreRules
{
    public const int MaxScore = 1_000_000;
    private const int BreakHeal = 3;      // 이웃한 두 값의 증가폭이 점수 규칙을 벗어난 구간: 한쪽에서 값을 이만큼까지 버려 앞뒤가 규칙대로 이어지면 그 값들을 오독으로 보고 버린다

    /// <summary>score 가 규칙으로 만들어질 수 있으면 판정 누적 합 m(1% 단위), 아니면 null.</summary>
    public static long? LatticeM(long score, long notes)
    {
        if (score < 0 || score > MaxScore) return null;
        long den = notes * 100;
        long m = (score * den + MaxScore - 1) / MaxScore;
        return (m * MaxScore) / den == score && m <= den ? m : null;
    }

    public static bool OnLattice(long score, long notes) => LatticeM(score, notes) is not null;

    /// <summary>두 값 사이의 증가량(1% 단위)이 판정들의 합으로 설명되는가. 한 구간에 1% 판정은 두 번까지만 인정한다.</summary>
    public static bool StepOk(long dm) => dm >= 1 && dm % 10 <= 2;

    /// <summary>읽힌 값들만으로 그 판의 노트 수를 맞춘다. 근거가 부족하면 null.</summary>
    public static int? FitNotes(IEnumerable<int> values, int lo = 50, int hi = 4000, int minValues = 15, double minRate = 0.7)
    {
        long[] v = values.Where(x => x > 0 && x <= MaxScore).Distinct().OrderBy(x => x).Select(x => (long)x).ToArray();
        if (v.Length < minValues) return null;
        var rate = new double[hi - lo + 1];
        int pick = 0;
        double best = double.NegativeInfinity;
        for (int n = lo; n <= hi; n++)
        {
            long den = n * 100L;
            int hits = 0;
            foreach (long x in v)
                if ((((x * den + MaxScore - 1) / MaxScore) * MaxScore) / den == x) hits++;
            rate[n - lo] = (double)hits / v.Length;
            // 노트 수가 클수록 격자가 촘촘해져 틀린 값도 우연히 맞는다. 그 몫(우연 적중률)을 빼고 견준다.
            double score = rate[n - lo] - Math.Min(1.0, n / 10000.0);
            if (score > best) { best = score; pick = n; }
        }
        int notes = pick;
        // 판정이 모두 10% 단위인 동안에는 누적 합이 항상 짝수라서 "노트 수의 절반"도 똑같이 맞는다.
        // 그 경우 절반 쪽에서는 누적 합의 끝자리가 5 인 값이 나오는데, 5% 판정은 없으므로 두 배가 맞다.
        int fives = 0;
        foreach (long x in v)
        {
            long m = (x * notes * 100 + MaxScore - 1) / MaxScore;
            if ((m * MaxScore) / (notes * 100L) == x && m % 10 == 5) fives++;
        }
        if (fives >= Math.Max(3, 0.10 * v.Length) && notes * 2 <= hi) notes *= 2;
        double finalRate = rate[notes - lo];
        double chance = Math.Min(1.0, notes / 10000.0);
        if (finalRate < minRate || finalRate < chance + 0.4) return null;     // 우연으로 설명되는 수준이면 믿지 않는다
        return notes;
    }

    /// <summary>FitNotes 가 고른 노트 수가 진짜의 1/2, 1/5, 1/10 일 때 바로잡는다. values 는 시간 순서의 판독값(-1 = 못 읽음).</summary>
    public static int RefineNotes(IReadOnlyList<int> values, int notes, int limit = 4000)
    {
        int[] scales = { 1, 2, 5, 10 };
        var kept = new Dictionary<int, int>();
        foreach (int k in scales)
            if (k == 1 || notes * k <= limit) kept[k] = VerifySequence(values, notes * k).Count(x => x);
        int best = kept.Values.Max();
        if (kept[1] >= 0.6 * best) return notes;
        return notes * scales.Where(k => kept.ContainsKey(k) && kept[k] >= 0.9 * best).Min();
    }

    /// <summary>
    /// 등록 판단에만 쓴다(새 판 알아채기·치는 중 한도·위치 고정에는 쓰지 않는다). RefineNotes 가 고른 notes 가 진짜의 1/2·1/5·1/10 인 채 남은 것을 바로잡는다.
    /// 판정이 1% 를 빼면 모두 10 의 배수라, 1% 판정이 쌓인 수가 2·5·10 으로 나뉘는 동안에는 작은 수로도 모든 값이 맞는다.
    /// 정확도가 높은 판에서 곡 끝에야 1% 가 나오면 FitNotes·RefineNotes 가 작은 수에 머물고, 그 뒤의 값과 최종 점수는 작은 수의 격자에 없어 거절된다.
    /// 그래서 배수 K 로는 순서·증가량 검사까지 통과하는데(통과하는 값이 notes 로 통과하는 값보다 적지 않을 때만) 견줄 수의 격자에는 없는 서로 다른 값을 근거로 센다.
    /// 견줄 수는 notes 와, notes 의 2·5·10배 가운데 K 의 격자를 품지 않는(K 의 배수가 아닌) 수다. 통과하는 값이 notes 보다 적은 수는 견주지 않는다.
    /// K 의 약수는 그 밖에는 모두 견주고, 약수가 아닌 수는 K 만큼 통과할 때만 견준다(K 만큼 그럴듯한 다른 수). 이때 한 가지 오독이 그 수의 격자 밖 값을
    /// 둘 이상 설명하면 그 값이 나온 화면은 K 의 통과 장수에서 빼고 견준다(ShiftFrames. 곡 끝 오독이 K 의 장수만 부풀리는 것을 막는다).
    /// K 의 절반이 견줄 후보(notes 의 1·2·5·10배)에 없으면(K 가 짝수 notes 의 5배일 때) 진짜 수가 그 절반일 수 있다. 절반으로 통과하는 장수가
    /// 같은 식으로 뺀 K 의 통과 장수보다 많으면 K 를 고르지 않는다(예: 1,500노트 판을 600 에서 시작해 곡 끝 오독으로 3,000 을 고르는 것).
    /// 그렇지 않아도, K 로 통과하고 절반의 격자에 없는 값을 모두 한 가지 오독으로 되돌렸을 때 K 로 통과한 화면이 모두 절반의 검사를 통과하면 K 를 고르지 않는다
    /// (ShiftReverts. 두 장수가 같을 때도 막도록, 절반이 견줄 후보에 없을 때마다 본다).
    /// 견줄 수마다 한 가지 오독(OneShift)이 둘 이상 설명하는 값은 빼고 세며,
    /// 그 가운데 가장 적은 수가 minExtra 개 이상이어야 K 를 고른다(그런 K 가 여럿이면 근거가 가장 많은 것, 같으면 작은 것).
    /// 한 자리를 되풀이해 잘못 읽으면 다른 후보의 격자에 맞는 값이 곡 끝에 이어질 수 있다.
    /// 진짜 노트 수가 K 의 약수(1,000 → 2,000)이거나 약수가 아닌 수(1,000 → 400)여도, 그 수와 견주면 오독만 남아 모두 빠진다.
    /// 근거가 모자라면 notes 를 그대로 두어 등록은 지금처럼 거절된다. 최종 점수는 보지 않는다(플레이 중 값만 본다).
    /// 기어 표본 270개에서 맞는 노트 수에서 시작하면 바뀐 판이 없고, 1/2·1/5·1/10 에서 시작한 151쌍은 모두 맞는 수로 돌아온다.
    /// </summary>
    public static int SettleNotes(IReadOnlyList<int> values, int notes, int limit = 4000, int minExtra = 3)
    {
        int kept = VerifySequence(values, notes).Count(x => x);
        int[] scales = { 2, 5, 10 };
        var passed = new Dictionary<int, bool[]>();
        foreach (int j in scales)
            if (notes * j <= limit) passed[notes * j] = VerifySequence(values, notes * j);
        int pick = 1, most = 0;
        foreach (int k in scales)
        {
            int big = notes * k;
            if (!passed.TryGetValue(big, out bool[]? keep)) continue;
            int bigKept = keep.Count(x => x);
            if (bigKept < kept) continue;
            int half = big / 2;
            if (big % 2 == 0 && half != notes && !passed.ContainsKey(half))
            {
                var (hs, hf) = ShiftFrames(values, keep, half);
                if (VerifySequence(values, half).Count(x => x) > bigKept - (hs >= 2 ? hf : 0)) continue;
                if (ShiftReverts(values, keep, half)) continue;
            }
            var compare = new List<int> { notes };
            foreach (var (other, otherKeep) in passed)
            {
                if (other == big || other % big == 0) continue;
                int otherKept = otherKeep.Count(x => x);
                if (otherKept < kept) continue;
                if (big % other == 0) { compare.Add(other); continue; }
                var (shown, frames) = ShiftFrames(values, keep, other);
                if (otherKept >= bigKept - (shown >= 2 ? frames : 0)) compare.Add(other);
            }
            int count = int.MaxValue;
            foreach (int other in compare)
            {
                var extra = new HashSet<int>();
                for (int i = 0; i < keep.Length; i++)
                    if (keep[i] && !OnLattice(values[i], other)) extra.Add(values[i]);
                int misread = OneShift(extra, other);
                count = Math.Min(count, extra.Count - (misread >= 2 ? misread : 0));
            }
            if (count >= minExtra && count > most) { most = count; pick = k; }
        }
        return notes * pick;
    }

    /// <summary>
    /// values 가운데 한 가지 오독, 곧 같은 자리 p 를 같은 폭 d 만큼(그 자리 안에서, 올림·내림 없이) 되돌리면 notes 의 격자에 오르는 값이 가장 많을 때의 수.
    /// 한 숫자를 다른 한 숫자로 읽는 것(0 → 5)도, 숫자마다 같은 만큼 높게 읽는 것(5 → 8 과 0 → 3)도 여기에 든다.
    /// 예: 1,000노트에서 일의 자리 0 을 5 로 계속 읽으면 988,905·995,905 처럼 2,000노트의 격자에 맞는 값이 이어진다(일의 자리 −5 로 모두 설명된다).
    /// </summary>
    public static int OneShift(IReadOnlyCollection<int> values, int notes)
    {
        int best = 0;
        for (int p = 1; p <= 100_000; p *= 10)
            for (int d = -9; d <= 9; d++)
            {
                if (d == 0) continue;
                int hit = 0;
                foreach (int x in values)
                {
                    int digit = x / p % 10 + d;
                    if (digit >= 0 && digit <= 9 && OnLattice(x + (long)d * p, notes)) hit++;
                }
                best = Math.Max(best, hit);
            }
        return best;
    }

    /// <summary>
    /// SettleNotes 가 약수가 아닌 수 other 를 견줄지 정할 때 쓴다. keep 이 통과시킨 값 가운데 other 의 격자에 없는 서로 다른 값을,
    /// 한 가지 오독(OneShift 와 같은 자리·같은 폭)이 가장 많이 설명할 때의 (값 수, 그 값이 나온 화면 수. 되풀이해 읽은 화면도 센다).
    /// 값 수가 같은 오독이 여럿이면 화면이 가장 많은 것을 쓴다. 곡 끝의 오독 화면이 배수의 통과 장수를 부풀려 other 가 빠지는 것을 막는다.
    /// </summary>
    public static (int Shown, int Frames) ShiftFrames(IReadOnlyList<int> values, bool[] keep, int other)
    {
        var extra = new HashSet<int>();
        for (int i = 0; i < keep.Length; i++)
            if (keep[i] && !OnLattice(values[i], other)) extra.Add(values[i]);
        (int Shown, int Frames) best = (0, 0);
        for (int p = 1; p <= 100_000; p *= 10)
            for (int d = -9; d <= 9; d++)
            {
                if (d == 0) continue;
                var hit = new HashSet<int>();
                foreach (int x in extra)
                {
                    int digit = x / p % 10 + d;
                    if (digit >= 0 && digit <= 9 && OnLattice(x + (long)d * p, other)) hit.Add(x);
                }
                if (hit.Count == 0) continue;
                int frames = 0;
                for (int i = 0; i < keep.Length; i++)
                    if (keep[i] && hit.Contains(values[i])) frames++;
                if (hit.Count > best.Shown || (hit.Count == best.Shown && frames > best.Frames)) best = (hit.Count, frames);
            }
        return best;
    }

    /// <summary>
    /// SettleNotes 가 K 의 절반 other 가 견줄 후보에 없을 때 쓴다. keep 이 통과시킨 값 가운데 other 의 격자에 없는 서로 다른 값(둘 이상)을 모두
    /// 한 가지 오독(OneShift 와 같은 자리·같은 폭, 올림·내림 없이)으로 되돌릴 수 있고, 되돌린 값으로 keep 의 화면이 모두 other 의 검사(엄격한 쪽)를
    /// 통과하는 폭이 하나라도 있는가. 참이면 진짜 수를 other 로 보고 곡 끝을 잘못 읽었다고 해도 지금의 검사(격자·순서·증가량)와 어긋나지 않으므로
    /// K 로 올리지 않는다. 실제로 other 인 판에서 그 값들이 나올 수 있는지는 따지지 않는다. 되돌린 값은 검산에만 쓴다.
    /// </summary>
    public static bool ShiftReverts(IReadOnlyList<int> values, bool[] keep, int other)
    {
        var extra = new HashSet<int>();
        for (int i = 0; i < keep.Length; i++)
            if (keep[i] && !OnLattice(values[i], other)) extra.Add(values[i]);
        if (extra.Count < 2) return false;
        for (int p = 1; p <= 100_000; p *= 10)
            for (int d = -9; d <= 9; d++)
            {
                if (d == 0) continue;
                bool all = true;
                foreach (int x in extra)
                {
                    int digit = x / p % 10 + d;
                    if (digit < 0 || digit > 9 || !OnLattice(x + (long)d * p, other)) { all = false; break; }
                }
                if (!all) continue;
                int[] fixedValues = values.ToArray();
                for (int i = 0; i < keep.Length; i++)
                    if (keep[i] && extra.Contains(values[i])) fixedValues[i] += d * p;
                bool[] ok = VerifySequence(fixedValues, other);
                bool pass = true;
                for (int i = 0; i < keep.Length && pass; i++)
                    if (keep[i] && !ok[i]) pass = false;
                if (pass) return true;
            }
        return false;
    }

    /// <summary>가장 긴 "줄지 않는" 부분열의 위치.</summary>
    public static List<int> Lnds(IReadOnlyList<long> values)
    {
        var tails = new List<long>();
        var tailIndex = new List<int>();
        var prev = new int[values.Count];
        for (int i = 0; i < values.Count; i++)
        {
            long x = values[i];
            int lo = 0, hi = tails.Count;                 // bisect_right: x 보다 큰 첫 자리
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (x < tails[mid]) hi = mid; else lo = mid + 1;
            }
            int k = lo;
            prev[i] = k > 0 ? tailIndex[k - 1] : -1;
            if (k == tails.Count) { tails.Add(x); tailIndex.Add(i); }
            else { tails[k] = x; tailIndex[k] = i; }
        }
        var result = new List<int>();
        int at = tailIndex.Count > 0 ? tailIndex[^1] : -1;
        while (at >= 0) { result.Add(at); at = prev[at]; }
        result.Reverse();
        return result;
    }

    /// <summary>
    /// 시간 순서로 늘어선 판독값(-1 = 못 읽음) 중 규칙을 모두 통과한 것을 true 로 표시한다.
    /// 1) 산식 격자 위  2) 시간 순서대로 줄지 않음  3) 이웃 값과의 증가폭이 판정 합으로 설명됨.
    /// 통과하지 못한 값은 버릴 뿐, 다른 값으로 바꾸지 않는다.
    /// tolerant(등록 판단의 검산 근거에만 쓴다): 이웃한 두 값의 증가폭이 점수 규칙을 벗어났는데 둘 중 어느 한 값을 빼도 규칙에 맞지 않을 때,
    /// 한쪽에서 값을 BreakHeal 개까지 버려 앞뒤가 규칙대로 이어지면 그 값들을 오독으로 보고 버리고, 그래도 맞지 않으면 그 구간을 "끊긴 자리"로 받아들여
    /// 양쪽을 모두 둔다(받아들이는 수에 상한은 없다: 맥스 판정으로 플레이하면 1% 판정이 자주 나온다). 0.2초마다 뽑은 값 사이에는 1% 판정이 세 번 이상 몰릴 수 있고(Boom!),
    /// tolerant 가 아니면 그런 구간 하나 때문에 곡의 절반이 버려진다. 노트 수를 고를 때(RefineNotes)에는 쓰지 않는다: 거기서는 그 "크게 버려짐"이 신호다.
    /// </summary>
    public static bool[] VerifySequence(IReadOnlyList<int> values, int notes, bool tolerant = false)
    {
        var keep = new bool[values.Count];
        var index = new List<int>();
        for (int i = 0; i < values.Count; i++)
            if (values[i] >= 0 && OnLattice(values[i], notes)) index.Add(i);
        if (index.Count == 0) return keep;
        List<int> chain = Lnds(index.Select(i => (long)values[i]).ToArray()).Select(k => index[k]).ToList();
        var support = new Dictionary<int, int>();
        foreach (int i in chain) support[values[i]] = support.GetValueOrDefault(values[i]) + 1;
        var dropped = new HashSet<int>();
        var accepted = new HashSet<(int, int)>();
        while (true)
        {
            int[] vals = support.Keys.Where(x => !dropped.Contains(x)).OrderBy(x => x).ToArray();
            long[] ms = vals.Select(x => LatticeM(x, notes)!.Value).ToArray();
            bool PairOk(int a, int b) => StepOk(ms[b] - ms[a]);
            int bad = -1;
            for (int k = 1; k < vals.Length; k++)
                if (!PairOk(k - 1, k) && !accepted.Contains((vals[k - 1], vals[k]))) { bad = k; break; }
            if (bad < 0) break;
            int va = vals[bad - 1], vb = vals[bad];
            bool okWithoutB = bad + 1 >= vals.Length || PairOk(bad - 1, bad + 1);
            bool okWithoutA = bad - 2 < 0 || PairOk(bad - 2, bad);
            if (okWithoutB && !okWithoutA) dropped.Add(vb);
            else if (okWithoutA && !okWithoutB) dropped.Add(va);
            else if (tolerant && !okWithoutA && !okWithoutB)
            {
                int right = 0, left = 0;                 // 이어 붙이려고 버릴 값의 수(0 = 못 이음)
                for (int j = 2; j <= BreakHeal && right == 0; j++)
                    if (bad + j >= vals.Length || PairOk(bad - 1, bad + j)) right = j;
                for (int j = 2; j <= BreakHeal && left == 0; j++)
                    if (bad - 1 - j < 0 || PairOk(bad - 1 - j, bad)) left = j;
                if (right == 0 && left == 0) { accepted.Add((va, vb)); continue; }
                int[] after = right > 0 ? vals[bad..Math.Min(vals.Length, bad + right)] : Array.Empty<int>();
                int[] before = left > 0 ? vals[Math.Max(0, bad - left)..bad] : Array.Empty<int>();
                bool dropAfter = left == 0
                    || (right > 0 && (after.Length, after.Sum(x => support[x])).CompareTo((before.Length, before.Sum(x => support[x]))) <= 0);   // 버릴 값이 적은 쪽, 같으면 그 값들이 읽힌 횟수(support)가 적은 쪽, 그것도 같으면 뒤쪽
                foreach (int x in dropAfter ? after : before) dropped.Add(x);
            }
            else if (support[va] < support[vb]) dropped.Add(va);
            else if (support[vb] < support[va]) dropped.Add(vb);
            else { dropped.Add(va); dropped.Add(vb); }
        }
        foreach (int i in chain)
            if (!dropped.Contains(values[i])) keep[i] = true;
        return keep;
    }
}
