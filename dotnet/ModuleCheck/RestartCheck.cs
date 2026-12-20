// 새 판 알아채기 규칙(RestartWatch)만 따로 본다: 만든 연속 판독값을 넣어, 알아채야 할 때와 알아채면 안 될 때를 확인한다.
// 영상도 모델도 쓰지 않는다. 규칙을 고칠 때 먼저 돌린다. '아' 절은 등록 때의 노트 수 배수 고르기(ScoreRules.SettleNotes)를 같은 방식으로 본다.
//
// 실행: dotnet run -c Release -- restart
using DjmaxScore;

public static class RestartCheck
{
    private static int Passed(List<int> values, int notes)
    {
        bool[] keep = ScoreRules.VerifySequence(values, notes);
        return Enumerable.Range(0, keep.Length).Where(k => keep[k]).Select(k => values[k]).Distinct().Count();
    }

    /// <summary>
    /// 0.1초마다의 판독값을 처음부터 넣어 고정 → 지난 값 → 새 판 → 등록 판단까지 잇는다. final 은 등록 때 화면에 남은 점수.
    /// 고정(Locator)과 추적기는 화면을 읽어야 해서 쓰지 못한다: 고정 조건과 지난 값을 받아들이는 규칙(줄지 않음, 격자, 오를 수 있는 한도)을 같은 식으로 흉내 낸다.
    /// 플레이 근거·한도의 수·새 판·등록 판단은 제품의 것을 그대로 쓴다.
    /// </summary>
    private static (int Restarts, string Outcome, int Least, int Most, int Rise) Flow(IEnumerable<(double At, int Value)> reads, int final)
    {
        var seen = new List<int>();
        PlayLog? play = null;
        RiseLimit? rise = null;
        var watch = new RestartWatch();
        int least = 0, most = 0, last = 0, restarts = 0;
        double lastAt = 0, end = 0;
        foreach (var (at, value) in reads)
        {
            end = at;
            if (play is null || rise is null)
            {
                seen.Add(value);
                var distinct = seen.Where(v => v > 0).Distinct().ToList();
                if (distinct.Count < 15 || ScoreRules.FitNotes(distinct) is not int fit) continue;
                int refined = ScoreRules.RefineNotes(seen, fit);
                if (Passed(seen, fit) < Locator.LockValues && (refined == fit || Passed(seen, refined) < Locator.LockValues)) continue;
                least = fit; most = refined; last = value; lastAt = at;
                play = new PlayLog(0.2); rise = new RiseLimit(fit, refined);
                continue;
            }
            if (!play.Due(at)) continue;
            play.Offer(at, value, true);
            rise.Offer(at, value, true);
            int high = last;
            double highAt = lastAt;
            bool on = ScoreRules.OnLattice(value, most) || (most * 2 <= 4000 && ScoreRules.OnLattice(value, most * 2));
            if (value >= last && on && value - last <= (50 * Math.Max(0.0, at - lastAt) + 2) * ScoreRules.MaxScore / rise.Notes + 1) { last = value; lastAt = at; }
            PlayLog log = play;
            if (!watch.Offer(at, value, true, high, highAt, most, rise.Notes, () => log.Evidence(), 50)) continue;
            var run = watch.Run.ToArray();
            play = new PlayLog(0.2);
            foreach (var (when, v) in run) play.Offer(when, v, true);
            last = run[^1].Value; lastAt = run[^1].At;
            watch.Reset(); rise.StartOver(); restarts++;
        }
        if (play is null || rise is null) return (0, "고정 안 됨", 0, 0, 0);
        double press = end + 0.1;
        var judge = new RegistrationJudge(press, play.Evidence(settle: true));
        JudgeResult? result = null;
        if (judge.Blocked == "")
            for (int k = 1; k < 20 && result is null; k++) result = judge.Offer(press + k * 0.1, final, true);
        return (restarts, judge.Blocked != "" ? judge.Blocked : $"{result?.State} {result?.Score}", least, most, rise.Notes);
    }

    /// <summary>판정 누적 합 m(1% 단위)의 점수.</summary>
    private static int Score(int m, int notes) => (int)((long)m * 10000 / notes);

    /// <summary>앞 판의 근거: 노트 수와, 규칙을 통과한 마지막 값·그 시각. values 는 규칙을 통과한 서로 다른 값의 수.</summary>
    private static PlayEvidence Known(int notes, int level, double levelAt, int values = 280) => new(values + 20, notes, values, 0.93, level, levelAt);

    private static readonly PlayEvidence Unknown = new(0, 0, 0, 0.0, null, null);

    public static int Run()
    {
        int bad = 0;
        void Check(string name, bool expected, int notes, int high, double highAt, PlayEvidence play, IEnumerable<(double At, int Value)> values, int? rise = null)
        {
            var watch = new RestartWatch();
            int seen = 0;
            bool got = false;
            foreach (var (at, value) in values)
            {
                seen++;
                if (watch.Offer(at, value, true, high, highAt, notes, rise ?? notes, () => play, 50)) { got = true; break; }
            }
            bool ok = got == expected;
            if (!ok) bad++;
            Console.WriteLine($"{(ok ? "맞음" : "틀림 <<<<<")} | {name}: {(got ? $"새 판으로 봄(값 {seen}개째)" : "새 판으로 보지 않음")} (기대: {(expected ? "봄" : "보지 않음")})");
        }
        IEnumerable<(double, int)> Every(double from, double step, IEnumerable<int> values) => values.Select((v, k) => (from + step * k, v));
        IEnumerable<(double, int)> Rising(double from, int count, int notes, int start = 0, int perStep = 300) =>
            Enumerable.Range(1, count).Select(k => (from + 0.2 * k, Score(start + perStep * k, notes)));

        Console.WriteLine("--- 가. 녹화를 실제 시간으로 앱에 넣은 시험의 4-14 RIGHT(EXTENSION 2. 노트 798, 고정 때 399). 진단 기록에 남은 값 그대로");
        // 추적기의 지난 값이 높은 오독 865802(63.2초쯤, 진짜는 665802)로 어긋나 있었고, 66.7초부터 맨 앞자리 7 이 4 로 읽혔다.
        int[] four = { 419561, 424448, 426954, 430714, 435726, 439486 };
        Check("지난 값이 높은 오독으로 어긋난 뒤 앞자리가 4 로 읽힘, 앞 판의 근거 있음(마지막 값 719561)", false, 399, 865802, 63.2, Known(798, 719561, 66.48), Every(66.70, 0.22, four));
        Check("같은 값들, 앞 판의 근거를 모를 때(근거가 막았음을 보인다. 남는 틈)", true, 399, 865802, 63.2, Unknown, Every(66.70, 0.22, four));

        Console.WriteLine("--- 나. 맨 앞자리가 바뀌거나 빠진 값 (진짜 점수 719561 → 739486 에서 십만의 배수를 뺀 것)");
        int[] one = four.Select(v => v - 300000).ToArray(), dropped = four.Select(v => v - 400000).ToArray();
        Check("앞자리가 1 로 읽힘, 방금까지 읽던 점수 바로 뒤", false, 399, 719561, 66.48, Known(798, 719561, 66.48), Every(66.70, 0.22, one));
        Check("앞자리가 1 로 읽힘, 근거를 모를 때(시작하는 값의 한도가 막는다)", false, 399, 719561, 66.48, Unknown, Every(66.70, 0.22, one));
        Check("앞자리가 빠짐(다섯 자리), 방금까지 읽던 점수 바로 뒤", false, 399, 719561, 66.48, Known(798, 719561, 66.48), Every(66.70, 0.22, dropped));
        Check("앞자리가 빠짐, 근거를 모를 때(남는 틈)", true, 399, 719561, 66.48, Unknown, Every(66.70, 0.22, dropped));
        Check("앞자리가 빠짐, 올바른 값을 읽은 지 20초 뒤(남는 틈)", true, 399, 719561, 46.7, Known(798, 719561, 46.7), Every(66.70, 0.22, dropped));

        Console.WriteLine("--- 다. 진짜 다시 시작 (0 에서 오른다. 0.2초마다 노트 3개씩)");
        Check("5초 뒤, 근거 있음", true, 399, 719561, 66.65, Known(798, 719561, 66.65), Rising(71.65, 8, 798));
        Check("5초 뒤, 근거를 모를 때", true, 399, 719561, 66.65, Unknown, Rising(71.65, 8, 798));
        Check("5초 뒤, 진짜 노트 수로 고정된 경우", true, 798, 719561, 66.65, Known(798, 719561, 66.65), Rising(71.65, 8, 798));
        Check("새 판의 앞부분을 못 읽고 20초 뒤 큰 값부터", true, 399, 719561, 66.65, Known(798, 719561, 66.65), Rising(86.65, 8, 798, 20000));
        Check("최종 점수 뒤 8초", true, 399, 992493, 88.9, Known(798, 992493, 88.9), Rising(96.9, 8, 798, 0, 200));
        Check("지난 값이 높은 오독으로 어긋나 있어도(865802) 진짜 다시 시작은 알아챔", true, 399, 865802, 63.2, Known(798, 719561, 66.65), Rising(71.65, 8, 798));
        Check("앞 판이 짧아 근거가 이미 새 판의 값을 따라갈 때", true, 399, 80000, 20.0, Known(798, Score(1500, 798), 26.0), Rising(25.0, 8, 798));
        // 노트가 많은 곡(2000)을 2초 만에 다시 시작: 처음에는 앞자리만 바뀐 값과 가를 수 없어 미뤄지고, 몇 초 뒤에 알아챈다.
        Check("노트 2000, 2초 뒤(처음 여섯 값으로는 못 가름)", false, 2000, 500000, 60.0, Known(2000, 500000, 60.0), Rising(62.0, 6, 2000));
        Check("노트 2000, 2초 뒤(값 서른 개 안에는 알아챔)", true, 2000, 500000, 60.0, Known(2000, 500000, 60.0), Rising(62.0, 30, 2000));

        Console.WriteLine("--- 라. 고정 때의 노트 수가 진짜보다 큰 판 (격자는 3990, 바로잡기 전의 수는 399)");
        // 0.2초마다 노트 수를 steps 대로 늘린다. 33번째부터 열한 번째마다 90%, 나머지는 100%.
        IEnumerable<(double, int)> Play(double from, int count, int notes, int[] steps)
        {
            int n = 0, sum = 0;
            for (int i = 0; i < count; i++)
            {
                for (int k = 0; k < steps[i % steps.Length] && n < notes; k++) { n++; sum += n >= 33 && n % 11 == 0 ? 90 : 100; }
                yield return (from + 0.2 * i, Score(sum, notes));
            }
        }
        int[] dense = { 1, 1, 1, 3 }, chords = { 1, 0, 1, 1, 2 };
        Check("노트 798, 0.2초에 셋까지 오르는 새 판", true, 3990, 894736, 47.8, Known(798, 894736, 47.8), Play(50.8, 60, 798, dense), 399);
        Check("노트 399, 0.2초에 둘까지 오르는 새 판", true, 3990, 894736, 71.8, Known(399, 894736, 71.8), Play(74.8, 60, 399, chords), 399);
        Check("노트 798, 같은 새 판을 큰 노트 수로 한도까지 재면 놓친다(한도를 나눈 까닭)", false, 3990, 894736, 47.8, Known(798, 894736, 47.8), Play(50.8, 400, 798, dense));
        Check("앞자리가 1 로 읽힘, 방금까지 읽던 점수 바로 뒤", false, 3990, 719561, 66.48, Known(798, 719561, 66.48), Every(66.70, 0.22, one), 399);
        Check("앞자리가 빠짐, 방금까지 읽던 점수 바로 뒤", false, 3990, 719561, 66.48, Known(798, 719561, 66.48), Every(66.70, 0.22, dropped), 399);
        Check("노트 798, 5초 뒤의 새 판", true, 3990, 894736, 47.8, Known(798, 894736, 47.8), Play(52.8, 60, 798, dense), 399);
        Check("노트 399, 5초 뒤의 새 판", true, 3990, 894736, 71.8, Known(399, 894736, 71.8), Play(76.8, 60, 399, chords), 399);
        // "앞자리만 바뀐 값"은 고정 때의 수(3990)로 견주지 않는다. 진짜보다 큰 수로 견주면 오를 수 있는 범위가 좁게 잡혀, 지난 값이 십만의 배수 바로 아래일 때
        // 진짜 다시 시작이 "앞 판의 점수가 조금 오른 값"으로 설명된다. 곡의 앞부분에서는 뒤따르는 값들도 차례로 설명되다가 지난 값의 절반을 넘어서 끝까지 놓친다.
        Check("노트 798, 80번째(지난 값 99624)에서 그만두고 3초 뒤의 새 판을 처음 여섯 값으로 알아챔", true, 3990, Score(7950, 798), 10.6, Known(798, Score(7950, 798), 10.6, 40), Play(13.6, 6, 798, dense), 399);
        Check("노트 399, 40번째(지난 값 100000)에서 그만두고 3초 뒤의 새 판을 처음 여덟 값으로 알아챔", true, 3990, Score(3990, 399), 10.0, Known(399, Score(3990, 399), 10.0, 30), Play(13.0, 8, 399, chords), 399);

        // 한도에 쓰는 노트 수(RiseLimit): 작은 쪽으로 시작해, 고정 뒤에 읽은 값이 모일 때마다 다시 맞춘다.
        void Settle(string name, int expected, int least, int most, IEnumerable<(double At, int Value)> values, IEnumerable<(double At, int Value)>? again = null)
        {
            var rise = new RiseLimit(least, most);
            foreach (var (at, value) in values) rise.Offer(at, value, true);
            if (again is not null) { rise.StartOver(); foreach (var (at, value) in again) rise.Offer(at, value, true); }
            bool ok = rise.Notes == expected;
            if (!ok) bad++;
            Console.WriteLine($"{(ok ? "맞음" : "틀림 <<<<<")} | {name}: {least}~{most} → {rise.Notes} (기대: {expected})");
        }
        Settle("노트 399 를 3990 으로도 본 판: 작은 쪽이 진짜", 399, 399, 3990, Play(10, 60, 399, chords));
        Settle("노트 1770 을 177 로도 본 판: 큰 쪽이 진짜", 1770, 177, 1770, Play(10, 60, 1770, dense));
        Settle("값이 모자라면 작은 쪽 그대로", 177, 177, 1770, Play(10, 30, 1770, dense));
        // 처음 perfect 개는 모두 100% 이고 그 뒤로 일곱 번째마다 90%: 90% 가 나오기 전에는 1/5 로도 모두 맞는다.
        IEnumerable<(double, int)> Clean(double from, int count, int notes, int perfect)
        {
            int sum = 0;
            for (int n = 1; n <= count; n++) { sum += n > perfect && n % 7 == 0 ? 90 : 100; yield return (from + 0.2 * (n - 1), Score(sum, notes)); }
        }
        Settle("노트 545, 처음 60개가 모두 100%: 아직 가를 수 없어 작은 쪽", 109, 109, 545, Clean(10, 60, 545, 60));
        Settle("노트 545, 같은 판을 더 치면: 큰 쪽이 진짜", 545, 109, 545, Clean(10, 200, 545, 60));
        Settle("노트 545, 다시 시작해도 앞 판에서 안 수를 그대로", 545, 109, 545, Clean(10, 200, 545, 60), Clean(60, 60, 545, 60));
        // 일곱 번째만 90% 이고 나머지는 모두 100%: 몇 번을 다시 맞춰도 1/10 이 그대로 맞는다(남는 틈: 한도가 열 배 넓은 채로 남는다. 앞자리 오독을 새 판으로 보는 것은 RestartWatch 가 거른다).
        // 값의 수가 노트 수보다 많다고 큰 쪽으로 올리지 않는 까닭은 아래 "사"의 모두 100% 인 판.
        IEnumerable<(double, int)> Near(double from, int count, int notes) =>
            Enumerable.Range(0, count).Select(k => (from + 0.2 * k, Score(100 * Math.Min(notes, 15 + 3 * k) - 10, notes)));
        Settle("노트 1770, 거의 모두 100%: 끝까지 작은 쪽에 머문다", 177, 177, 1770, Near(10, 420, 1770));
        Settle("노트 399 를 3990 으로도 본 판을 끝까지: 작은 쪽 그대로", 399, 399, 3990, Play(10, 400, 399, chords));

        Console.WriteLine("--- 바. 판정이 거의 모두 100% 인 판 (노트 1770, 일곱 번째만 90%. 격자는 1770 인데 근거와 한도의 수는 177 에 머문다)");
        int Kept(int n) => Score(100 * n - 10, 1770);     // n 번째 노트까지 친 점수
        var lost = Enumerable.Range(0, 7).Select(k => (116.6 + 0.2 * k, Kept(1743 + 3 * k) - 900000)).ToArray();     // 십만 자리 9 가 일곱 번 이어서 빠져 읽힘
        // 근거의 노트 수(177)로는 오를 수 있는 범위가 0.4초 만에 십만을 넘어 견줄 수 없다. 노트 수는 읽힌 서로 다른 점수의 수보다 적을 수 없으므로, 그때까지 값이 570개 읽혔으면
        // 177 의 다섯 배(885)로 견준다. 고정 때의 수(1770, 885, 177)가 무엇이든 결과가 같다.
        Check("끝 무렵에 앞자리가 일곱 번 빠져 읽힘, 한도의 수가 아직 177", false, 1770, Kept(1740), 116.4, Known(177, Kept(1740), 116.4, 570), lost, 177);
        Check("같은 값들, 한도의 수가 1770 으로 바로잡힌 뒤", false, 1770, Kept(1740), 116.4, Known(177, Kept(1740), 116.4, 570), lost, 1770);
        Check("같은 값들, 고정 때의 수가 885 인 판", false, 885, Kept(1740), 116.4, Known(177, Kept(1740), 116.4, 570), lost, 177);
        Check("같은 값들, 고정 때의 수도 177 인 판(판정이 모두 100%)", false, 177, Kept(1740), 116.4, Known(177, Kept(1740), 116.4, 570), lost);
        var mid = Enumerable.Range(0, 7).Select(k => (67.2 + 0.2 * k, Kept(1011 + 3 * k) % 100000)).ToArray();
        Check("67초쯤에 일곱 번 빠져 읽힘, 그때까지 읽은 값이 300개(두 배인 354 로 견줌)", false, 1770, Kept(1008), 67.0, Known(177, Kept(1008), 67.0, 300), mid, 177);
        // 남는 틈: 값이 아직 적으면 노트 수가 177 보다 많다는 것이 증명되지 않아 새 판으로 잘못 본다. 곡이 남아 있어 근거는 다시 쌓인다(아래 "사"의 33초쯤).
        var early = Enumerable.Range(0, 7).Select(k => (33.2 + 0.2 * k, Kept(495 + 3 * k) % 100000)).ToArray();
        Check("33초쯤에 일곱 번 빠져 읽힘, 그때까지 읽은 값이 160개(남는 틈)", true, 1770, Kept(492), 33.0, Known(177, Kept(492), 33.0, 160), early, 177);

        Console.WriteLine("--- 사. 고정부터 등록 판단까지 이은 흐름 (고정 조건과 추적기의 지난 값 규칙은 흉내)");
        // outcome 을 주면 등록이 그 까닭으로 거절되는 것을 기대한다(알려진 실패를 적어 둘 때만 쓴다).
        void Whole(string name, int restarts, int score, IEnumerable<(double, int)> reads, string? outcome = null)
        {
            var got = Flow(reads, score);
            string want = outcome ?? $"Accepted {score}";
            bool ok = got.Restarts == restarts && got.Outcome == want;
            if (!ok) bad++;
            Console.WriteLine($"{(ok ? "맞음" : "틀림 <<<<<")} | {name}: 고정 때 {got.Least}/{got.Most}, 끝의 한도 수 {got.Rise}, 새 판 {got.Restarts}번, 등록 {got.Outcome} (기대: 새 판 {restarts}번, {want})");
        }
        // 0.2초마다 steps 대로 치다가 cut 번째 노트에서 그만두고 gap 초 뒤에 처음부터 다시 치기를 times 번 한다. 마지막 판만 끝까지 친다.
        // 첫 판의 missLo~missHi 번째 노트에서는 만의 자리가 하나 낮게 읽힌다(고정 때의 수를 진짜보다 크게 만드는 오독). 그 뒤의 판은 처음부터 바르게 읽힌다.
        // every 번째 노트마다 90%(33번째부터). 0 이면 33번째 하나만 90%, -1 이면 모두 100% 다.
        IEnumerable<(double, int)> Again(int notes, int[] steps, int missLo, int missHi, int cut, double gap, int every = 11, int times = 1)
        {
            var one = new List<(int Count, int Value)>();
            int n = 0, sum = 0;
            for (int i = 0; n < notes; i++)
            {
                for (int k = 0; k < steps[i % steps.Length] && n < notes; k++) { n++; sum += n >= 33 && (every > 0 ? n % every == 0 : every == 0 && n == 33) ? 90 : 100; }
                one.Add((n, Score(sum, notes)));
            }
            double t = 0;
            for (int play = 0; play < times; play++, t += gap)
                foreach (var (count, value) in one.TakeWhile(x => x.Count <= cut))
                    for (int h = 0; h < 2; h++, t += 0.1) yield return (t, play == 0 && count >= missLo && count <= missHi ? value - 10000 : value);
            foreach (var (_, value) in one)
                for (int h = 0; h < 2; h++, t += 0.1) yield return (t, value);
            for (int h = 0; h < 10; h++, t += 0.1) yield return (t, one[^1].Value);
        }
        foreach (double gap in new[] { 3.0, 5.0 })
        {
            Whole($"노트 798, 720번째에서 그만두고 {gap}초 뒤 다시 시작", 1, 991228, Again(798, dense, 8, 14, 720, gap));
            Whole($"노트 399, 360번째에서 그만두고 {gap}초 뒤 다시 시작", 1, 991478, Again(399, chords, 5, 7, 360, gap));
            // 판정이 모두 100% 라 다시 맞춰도 399 가 그대로 맞는 판: 값의 수가 노트 수보다 많다고 한도를 고정 때의 큰 수(3990)로 재면 한도가 좁아져 새 판을 놓친다.
            Whole($"노트 798, 거의 모두 100%, 720번째에서 그만두고 {gap}초 뒤 다시 시작", 1, 999874, Again(798, dense, 8, 14, 720, gap, 0));
            Whole($"노트 798, 모두 100%, 720번째에서 그만두고 {gap}초 뒤 다시 시작", 1, 1000000, Again(798, dense, 8, 14, 720, gap, -1));
        }
        // 곡의 앞부분에서 그만두고 다시 시작하기를 되풀이한다(그만둘 때의 점수가 십만 바로 아래다). 고정 때의 수는 진짜보다 크다(399/3990).
        foreach (int times in new[] { 1, 7, 8 })
            Whole($"노트 798, 80번째에서 그만두고 3초 뒤 다시 시작하기를 {times}번", times, 991228, Again(798, dense, 8, 14, 80, 3.0, times: times));
        Whole("노트 399, 40번째에서 그만두고 3초 뒤 다시 시작하기를 9번", 9, 991478, Again(399, chords, 5, 7, 40, 3.0, times: 9));
        Whole("노트 798, 80번째에서 그만두고 5초 뒤 다시 시작하기를 8번", 8, 991228, Again(798, dense, 8, 14, 80, 5.0, times: 8));
        Whole("노트 798, 240번째에서 그만두고 3초 뒤 다시 시작하기를 3번", 3, 991228, Again(798, dense, 8, 14, 240, 3.0, times: 3));
        Whole("노트 798, 모두 100%, 80번째에서 그만두고 3초 뒤 다시 시작하기를 8번", 8, 1000000, Again(798, dense, 8, 14, 80, 3.0, -1, 8));
        Whole("노트 798, 모두 100%, 720번째에서 그만두고 3초 뒤 다시 시작하기를 3번", 3, 1000000, Again(798, dense, 8, 14, 720, 3.0, -1, 3));
        // 노트 1770 의 한 판: 처음 15개는 0.1초에 하나씩, 그 뒤로 0.2초마다 steps 대로. weak 번째 노트들만 90% 이고 나머지는 모두 100% 다.
        // from 번째 노트부터: 먼저 blank 번의 판독은 읽히지 않고(화면이 가려짐), 이어서 times 번의 판독은 십만 자리가 빠진다.
        IEnumerable<(double, int)> Single(int from, int times, int blank = 0, int[]? weak = null, int[]? steps = null, int notes = 1770)
        {
            weak ??= new[] { 7 }; steps ??= new[] { 3 };
            int Sum(int k) => 100 * k - 10 * weak.Count(w => w <= k);
            double t = 0;
            int n = 0, hidden = 0;
            for (; n < 15; t += 0.1) { n++; yield return (t, Score(Sum(n), notes)); }
            t += 0.1;
            for (int i = 0; n < notes; i++, t += 0.2)
            {
                n = Math.Min(notes, n + steps[i % steps.Length]);
                int value = Score(Sum(n), notes);
                if (n < from || hidden >= blank + times) yield return (t, value);
                else if (hidden++ >= blank) yield return (t, value % 100000);
            }
            for (int h = 0; h < 5; h++, t += 0.2) yield return (t, Score(Sum(notes), notes));
        }
        Whole("노트 1770, 앞자리가 빠지지 않은 판", 0, 999943, Single(0, 0));
        Whole("노트 1770, 끝 무렵에 앞자리가 여섯 번 빠짐", 0, 999943, Single(1743, 6));
        Whole("노트 1770, 끝 무렵에 앞자리가 일곱 번 빠짐", 0, 999943, Single(1743, 7));
        Whole("노트 1770, 끝 무렵에 앞자리가 열세 번 빠짐", 0, 999943, Single(1725, 13));
        // 값이 아직 적은 때(160개)에는 새 판으로 잘못 보지만(위 "바"의 남는 틈), 남은 곡에서 근거가 다시 쌓여 등록은 된다.
        Whole("노트 1770, 33초쯤에 앞자리가 일곱 번 빠짐", 1, 999943, Single(495, 7));
        Whole("노트 1770, 67초쯤에 앞자리가 일곱 번 빠짐", 0, 999943, Single(1011, 7));
        // 판정이 모두 100% 인 판: 고정 때의 두 수가 모두 177 이라 큰 수를 알려 주는 것이 없다. 읽힌 값의 수가 알려 준다.
        int[] none = Array.Empty<int>(), mixed = { 2, 3, 4 };
        Whole("노트 1770, 모두 100%, 앞자리가 빠지지 않은 판", 0, 1000000, Single(0, 0, 0, none, mixed));
        Whole("노트 1770, 모두 100%, 끝 무렵에 앞자리가 일곱 번 빠짐", 0, 1000000, Single(1743, 7, 0, none, mixed));
        Whole("노트 1770, 모두 100%, 끝 무렵에 앞자리가 열세 번 빠짐", 0, 1000000, Single(1725, 13, 0, none, mixed));
        Whole("노트 1770, 모두 100%, 1500번째에서 그만두고 3초 뒤 다시 시작", 1, 1000000, Again(1770, mixed, 0, 0, 1500, 3.0, -1));
        Whole("노트 1770, 모두 100%, 177번째에서 그만두고 3초 뒤 다시 시작하기를 5번", 5, 1000000, Again(1770, mixed, 0, 0, 177, 3.0, -1, 5));
        // 화면이 한동안 읽히지 않은 뒤에 앞자리가 빠진 값이 이어질 때: 증명된 노트 수(885)로 그 사이에 오를 수 있는 범위가 십만보다 좁은 동안(1.7초쯤)만 가를 수 있다.
        int[] two = { 7, 8 };
        Whole("노트 1770, 끝 무렵에 1.6초 못 읽은 뒤 앞자리가 일곱 번 빠짐", 0, 999943, Single(1722, 7, 7));
        Whole("노트 1770(7·8번째 90%), 끝 무렵에 1.6초 못 읽은 뒤 앞자리가 일곱 번 빠짐", 0, 999887, Single(1722, 7, 7, two));
        // 알려진 실패: 그보다 오래 못 읽은 뒤에 이어지면 새 판으로 잘못 보고, 곡이 끝나 가서 근거가 다시 쌓이지 못해 등록이 거절된다(틀린 점수가 등록되지는 않는다).
        Whole("알려진 실패 | 노트 1770, 끝 무렵에 1.8초 못 읽은 뒤 앞자리가 일곱 번 빠짐", 1, 999943, Single(1719, 7, 8), "NotEnoughPlayEvidence");
        Whole("알려진 실패 | 노트 1770(7·8번째 90%), 끝 무렵에 1.8초 못 읽은 뒤 앞자리가 일곱 번 빠짐", 1, 999887, Single(1719, 7, 8, two), "NotEnoughPlayEvidence");
        // 알려진 실패: 못 읽은 시간이 없어도 앞자리가 2.4초 넘게(값 열두 개 넘게) 이어서 빠지면, 여섯 값씩 다시 볼 때마다 마지막 바른 값에서 잰 시간이 늘어나
        // 어느 묶음에서는 가를 수 없게 된다. 판정이 보통인 판도 같다(노트 798 은 둘째 묶음, 1770 은 넷째 묶음).
        // 이어진 오독을 앞 판의 판독으로 쳐서 시간을 이어 재면 풀리지만, 그러면 처음 여섯 값이 오독으로 설명된 진짜 다시 시작을 끝까지 놓친다(지금은 몇 초 늦게 알아챈다).
        // 둘을 가르려면 "다시 시작한 판의 첫 점수는 앞 판의 마지막 판독에서 몇 초 안에는 못 온다"는 시간을 알아야 하는데, 그 시간을 정할 근거가 없다.
        int[] usual = Enumerable.Range(33, 766).Where(k => k % 11 == 0).ToArray();
        Whole("노트 1770, 모두 100%, 0.2초에 셋씩, 끝 무렵에 앞자리가 열두 번 빠짐", 0, 1000000, Single(1725, 12, 0, none));
        Whole("알려진 실패 | 노트 1770, 모두 100%, 0.2초에 셋씩, 끝 무렵에 앞자리가 열세 번 빠짐", 1, 1000000, Single(1725, 13, 0, none), "NotEnoughPlayEvidence");
        Whole("노트 1770, 끝 무렵에 앞자리가 열일곱 번 빠짐", 0, 999943, Single(1710, 17));
        Whole("알려진 실패 | 노트 1770, 끝 무렵에 앞자리가 열여덟 번 빠짐", 1, 999943, Single(1710, 18), "NotEnoughPlayEvidence");
        Whole("노트 798(판정이 보통인 판), 끝 무렵에 앞자리가 열한 번 빠짐", 0, 991228, Single(765, 11, 0, usual, null, 798));
        Whole("알려진 실패 | 노트 798(판정이 보통인 판), 끝 무렵에 앞자리가 열세 번 빠짐", 1, 991228, Single(759, 13, 0, usual, null, 798), "NotEnoughPlayEvidence");

        Console.WriteLine("--- 마. 그 밖");
        Check("낮은 오독 두 번", false, 399, 719561, 66.65, Unknown, new[] { (66.9, 19561), (67.1, 24448) });
        Check("오르던 낮은 값 사이에 지난 값 이상이 다시 읽힘", false, 399, 719561, 60.0, Unknown,
              new[] { (71.0, Score(300, 798)), (71.2, Score(600, 798)), (71.4, Score(900, 798)), (71.6, 720814), (71.8, Score(1200, 798)), (72.0, Score(1500, 798)), (72.2, Score(1800, 798)) });

        Console.WriteLine("--- 아. 등록 때 노트 수의 배수 고르기 (고정은 흉내 내지 않고 플레이 값을 처음부터 PlayLog 에 넣는다)");
        // 0.2초마다 묶음 하나(노트 5·4·6·7·3 을 되풀이). every 번째 묶음마다(0 이면 없음) 90% 한 노트(pair 면 두 노트), singles·weak 의 묶음에도 90% 한 노트,
        // one 번째와 ones 의 묶음마다 한 노트는 1%, breaks 의 묶음마다 한 노트는 BREAK. 요청 전 끝의 misread 개 값은 일의 자리를 delta 만큼 높여 읽는다(합성 오독. pos 가 있으면 그 자리 숫자만 delta 만큼 옮기고 0~9 를 넘으면 그대로 둔다).
        // again 이면 요청 전 마지막 값을 그만큼 0.2초마다 더 읽는다(요청도 그만큼 늦다). 요청 뒤에는 0.1초마다 열 번 shown(0 이면 마지막 플레이 값: 오독이 이어진다)을 주고 끝낸다. want 가 없으면 거절, 0 이면 마지막 플레이 값의 수락을 기대한다.
        void Multiple(string name, int notes, int shown, int? want, int wantNotes, int misread = 0, int one = 0, bool pair = false, int[]? singles = null,
                      int every = 17, int[]? weak = null, int[]? ones = null, int[]? breaks = null, int delta = 5, int again = 0, int pos = 0)
        {
            int[] steps = { 5, 4, 6, 7, 3 };
            singles ??= Array.Empty<int>(); weak ??= Array.Empty<int>(); ones ??= Array.Empty<int>(); breaks ??= Array.Empty<int>();
            var values = new List<int>();
            int n = 0, g = 0;
            long m = 0;
            while (n < notes)
            {
                g++;
                int c = Math.Min(steps[(g - 1) % steps.Length], notes - n);
                n += c; m += 100L * c;
                if ((every > 0 && g % every == 0) || weak.Contains(g)) m -= pair ? 20 : 10;
                if (singles.Contains(g)) m -= 10;
                if (g == one) m -= 99;
                if (ones.Contains(g)) m -= 99;
                if (breaks.Contains(g)) m -= 100;
                values.Add((int)(m * 10000 / notes));
            }
            for (int i = values.Count - misread; i < values.Count; i++)
                if (pos == 0) values[i] += delta;
                else if (values[i] / pos % 10 + delta is >= 0 and <= 9) values[i] += delta * pos;
            for (int i = 0; i < again; i++) values.Add(values[^1]);
            if (shown == 0) shown = values[^1];
            if (want == 0) want = values[^1];
            var log = new PlayLog();
            for (int i = 0; i < values.Count; i++) log.Offer(0.2 * i, values[i], true);
            double press = 0.2 * values.Count;
            PlayEvidence play = log.Evidence(settle: true);
            var judge = new RegistrationJudge(press, play);
            JudgeResult? result = null;
            for (int k = 0; k < 10 && result is null && judge.Blocked == ""; k++) result = judge.Offer(press + 0.1 * k, shown, true);
            if (judge.Blocked == "") result ??= judge.Expire();
            bool accepted = result?.State == RegistrationState.Accepted;
            bool ok = play.NoteCount == wantNotes && (want is int w ? accepted && result!.Score == w : !accepted);
            if (!ok) bad++;
            string got = judge.Blocked != "" ? judge.Blocked : $"{result!.State} {result.Reason} {result.Score}";
            Console.WriteLine($"{(ok ? "맞음" : "틀림 <<<<<")} | {name}: 노트 {play.NoteCount}, 등록 {got} (기대: 노트 {wantNotes}, {(want is int x ? $"Accepted {x}" : "거절")})");
        }
        for (int k = 0; k <= 4; k++) Multiple($"1,000노트, 요청 전 끝의 값 {k}개와 요청 뒤를 일의 자리 5 로 읽음(진짜 998,900)", 1000, 998905, null, 1000, k);
        foreach (int k in new[] { 3, 4 }) Multiple($"1,000노트(첫 묶음에 1%), 요청 전 끝의 값 {k}개와 요청 뒤를 일의 자리 5 로 읽음(진짜 997,910)", 1000, 997915, null, 1000, k, 1);
        Multiple("1,000노트, 오독 없음", 1000, 998900, 998900, 1000);
        // 진짜 바로잡을 판: 90% 가 짝으로 나와 1,034 로도 맞다가(40~73번째 묶음만 홀수) 끝 무렵에 1% 하나가 나온다. 처음 고른 수는 1,034 다.
        foreach (int late in new[] { 390, 405 })
            Multiple($"2,068노트, 1% 하나가 {late}번째 묶음(414묶음 가운데)", 2068, 997103, 997103, 2068, 0, late, true, new[] { 40, 73 });
        // 합성 오답(거절해야 한다): 끝의 같은 오독이 진짜의 배수(1,000 → 2,000, 1,600 → 3,200)의 격자에 오른다
        int[] five = { 10, 20, 30, 40, 50 };
        Multiple("배수 격자의 끝 오독: 1,000노트(1% 는 190번째 묶음), 끝 3개와 요청 뒤를 일의 자리 +5 로 읽음(진짜 998,510)", 1000, 0, null, 200, 3, every: 0, weak: five, ones: new[] { 190 });
        foreach (int k in new[] { 7, 8 })
            Multiple($"배수 격자의 끝 오독: 1,600노트(첫 묶음 BREAK), 끝 {k}개와 요청 뒤를 일의 자리 +3 으로 읽음(진짜 998,250)", 1600, 0, null, 1600, k, breaks: new[] { 1 }, delta: 3);
        Multiple("배수 격자의 끝 오독: 1,600노트(BREAK 없음), 끝 8개와 요청 뒤를 일의 자리 +3 으로 읽음(진짜 998,875)", 1600, 0, null, 1600, 8, delta: 3);
        // 합성 오답: 진짜 수(1,000)가 고를 수(2,000)의 약수이지만 오독이 둘뿐인 판, 또는 고를 수(400)의 약수가 아닌 판
        foreach (var (late, k) in new[] { ((193, 197), 2), ((193, 197), 3), ((196, 198), 4) })
            Multiple($"1,000노트(1% 는 {late.Item1}·{late.Item2}번째 묶음), 끝 {k}개와 요청 뒤를 일의 자리 +5 로 읽음", 1000, 0, null, 200, k, every: 0, weak: five, ones: new[] { late.Item1, late.Item2 });
        // 막는 조건을 넓혀도 바로잡을 판: 곡 끝의 1% 두 번으로만 큰 수가 드러난다
        foreach (var (total, late, small) in new[] { (1000, (193, 197), 200), (1600, (312, 316), 320), (2000, (392, 396), 400), (3200, (630, 635), 640) })
            Multiple($"{total:N0}노트(1% 는 {late.Item1}·{late.Item2}번째 묶음, 처음 고른 수 {small}), 오독 없음", total, 0, 0, total, every: 0, weak: five, ones: new[] { late.Item1, late.Item2 });
        // 합성 오답 13건: 끝의 오독 화면이 고를 수(400)의 통과 장수를 부풀려, 진짜 수(1,000. 400 의 약수가 아님)가 견줄 수에서 빠지던 판
        int[] first = { 1, 2, 3, 4, 5 }, tenth = { 10, 11, 12, 13, 14 };
        foreach (var (layout, weakAt, late, k, again) in new[] {
                     ("1~5", first, (193, 195), 6, 1), ("1~5", first, (193, 195), 7, 0), ("1~5", first, (193, 195), 7, 1), ("1~5", first, (193, 195), 8, 0),
                     ("1~5", first, (193, 195), 8, 1), ("1~5", first, (193, 196), 7, 1), ("1~5", first, (193, 196), 8, 0), ("1~5", first, (193, 196), 8, 1),
                     ("1~5", first, (193, 197), 8, 1), ("10~14", tenth, (193, 195), 7, 1), ("10~14", tenth, (193, 195), 8, 0), ("10~14", tenth, (193, 195), 8, 1),
                     ("10~14", tenth, (193, 196), 8, 1) })
            Multiple($"약수가 아닌 진짜 수: 1,000노트(90% 는 {layout}번째 묶음, 1% 는 {late.Item1}·{late.Item2}번째), 끝 {k}개와 요청 뒤를 일의 자리 +5 로 읽음" +
                     (again > 0 ? ", 요청 전 마지막 값을 한 번 더 읽음" : ""), 1000, 0, null, 200, k, every: 0, weak: weakAt, ones: new[] { late.Item1, late.Item2 }, again: again);
        Multiple("약수가 아닌 진짜 수: 1,000노트(90% 는 1~5번째 묶음, 1% 는 193·196번째), 오독 없음", 1000, 0, 0, 1000, every: 0, weak: first, ones: new[] { 193, 196 });
        // 거절로 남는 판(합성): 곡 끝 1% 하나 뒤의 진짜 값이 한 가지 오독으로 600 의 격자에 올라, 600 과 견주게 되어 1,500 을 고르지 못하고 거절로 돌아간다
        Multiple("견줄 수가 늘어 거절: 1,500노트(90% 없음, 1% 는 289번째 묶음, 처음 고른 수 300), 오독 없음", 1500, 0, null, 300, every: 0, ones: new[] { 289 });
        // 합성 오답 둘: 진짜 수(1,500)가 견줄 후보(600 의 1·2·5·10배)에 없어, 끝의 십의 자리 오독(0·1·2 → 7·8·9)으로 3,000 을 고르던 판.
        // 오독이 없는 같은 판은 300 에서 1,500 으로 바로잡는다(K 의 절반 750 을 검산하는 판).
        foreach (var (late, k) in new[] { ((288, 294, 299), 6), ((288, 294, 298), 9) })
        {
            string at = $"1,500노트(90% 없음, 1% 는 {late.Item1}·{late.Item2}·{late.Item3}번째 묶음)";
            int[] lateOnes = { late.Item1, late.Item2, late.Item3 };
            Multiple($"절반이 후보에 없음: {at}, 끝 {k}개와 요청 뒤를 십의 자리 +7 로 읽음(0~2 만. 진짜 998,020)", 1500, 0, null, 600, k, every: 0, ones: lateOnes, delta: 7, pos: 10);
            Multiple($"절반이 후보에 없음: {at}, 오독 없음", 1500, 0, 0, 1500, every: 0, ones: lateOnes);
        }
        // 합성 오답: 절반(1,500)의 통과 장수와 오독 화면을 뺀 3,000 의 통과 장수가 같아 3,000 을 고르던 판
        foreach (var (late, k) in new[] { ((288, 294, 299), 4), ((288, 295, 298), 6) })
            Multiple($"절반과 장수가 같음: 1,500노트(90% 없음, 1% 는 {late.Item1}·{late.Item2}·{late.Item3}번째 묶음), 끝 {k}개와 요청 뒤를 십의 자리 +7 로 읽음(0~2 만. 진짜 998,020)",
                     1500, 0, null, 600, k, every: 0, ones: new[] { late.Item1, late.Item2, late.Item3 }, delta: 7, pos: 10);
        // 거절로 남는 판(합성): 곡 끝 1% 뒤의 값 둘을 750노트로 보고 한 가지 오독으로 되돌리면 지금의 격자·순서·증가량 검사를 모두 통과하므로
        // 1,500 으로 올리지 않고 거절로 돌아간다. 실제 750노트 판으로는 이 값들이 나올 수 없다
        // (앞 290장의 화면 사이 증가만 해도 노트가 적어도 812개 필요하다. 지금 검사는 구간마다 필요한 최소 노트 수를 더해 보지 않는다)
        Multiple("절반으로 되돌린 값도 통과해 거절: 1,500노트(90% 없음, 1% 는 292·294번째 묶음, 처음 고른 수 300), 오독 없음", 1500, 0, null, 300, every: 0, ones: new[] { 292, 294 });

        Console.WriteLine(bad == 0 ? "새 판 규칙 확인: 모두 맞음" : $"새 판 규칙 확인: 틀린 것 {bad}개");
        return bad;
    }
}
