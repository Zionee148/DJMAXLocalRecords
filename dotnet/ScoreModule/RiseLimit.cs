// 그 사이 시간에 점수가 오를 수 있는 한도를 잴 때 쓰는 노트 수.
//
// 까닭: 자리를 고정할 때는 값이 열 몇 개뿐이라 노트 수가 둘로 갈릴 수 있다(FitNotes 가 맞춘 작은 수와 RefineNotes 가 바로잡은 큰 수).
//   - 큰 쪽이 진짜보다 크면(798 을 3990 으로) 한도가 좁아져, 같은 곡을 다시 시작한 새 판의 정상적인 오름이 매번 한도를 넘는다. 새 판을 끝까지 놓치고,
//     앞 판과 새 판의 값이 섞여 등록이 거절된다.
//   - 작은 쪽이 진짜의 1/10 이면(1770 을 177 로) 한도가 열 배로 넓어져, 맨 앞자리가 가려져 잘못 읽힌 값을 새 판의 시작으로 잘못 본다.
// 그래서 작은 쪽으로 시작하고, 고정 뒤에 또렷이 읽은 값이 모일 때마다 그 값들로 다시 맞춘다. 한 번으로 끝내지 않는 까닭: 5의 배수인 곡은 90% 판정이 얼마쯤 나오기 전까지
// 노트 수의 1/5·1/10 로도 모든 값이 맞아서, 일찍 한 번만 맞추면 작은 쪽에 머문다. 두 수가 같으면 아무것도 하지 않는다.
namespace DjmaxScore;

internal sealed class RiseLimit
{
    private const int Enough = 40;          // 0.2초마다 또렷이 읽은 값이 이만큼 모일 때마다 다시 맞춘다
    private const int MinValues = 30;       // 점수 규칙을 통과한 서로 다른 값이 이만큼은 있어야 그 수를 쓴다
    private const double MinAgree = 0.6;    // 규칙을 통과한 몫의 하한(등록 판단과 같은 값)

    private readonly int _least, _most;
    private PlayLog? _log;                  // 두 수가 같으면 null
    private int _reads, _next = Enough;

    public RiseLimit(int least, int most)
    {
        Notes = _least = least; _most = most;
        if (least < most) _log = new PlayLog();
    }

    public int Notes { get; private set; }

    /// <summary>고정 뒤에 읽은 값 하나.</summary>
    public void Offer(double at, int value, bool clear)
    {
        if (_log is null || !_log.Offer(at, value, clear) || !clear || value <= 0 || ++_reads < _next) return;
        _next = _reads + Enough;
        PlayEvidence play = _log.Evidence();
        if (play.PlayValuesVerified >= MinValues && play.Agree >= MinAgree) Notes = Math.Clamp(play.NoteCount, _least, _most);
    }

    /// <summary>같은 곡을 다시 시작했다: 앞 판의 값과 섞이지 않게 처음부터 모은다. 노트 수는 같은 곡이므로 그대로 두고, 앞 판보다 많이 모였을 때부터 다시 맞춘다.</summary>
    public void StartOver()
    {
        if (_log is null) return;
        _log = new PlayLog(); _reads = 0;
    }
}
