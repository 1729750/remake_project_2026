using System.Collections;
using UnityEngine;

// 큐에 있는 카드의 대기 연출. 공격 카드는 발동 직전에 흔들리고(Shake), 스킬 카드는 커졌다 작아졌다 한다(Pulse).
//
// 카드 루트가 아니라 그 자식(Front)의 로컬 위치/크기만 바꾼다 — 슬롯 이동(CardVisual.MoveTo)과
// highlight 확대(HighlightScaler)는 루트를 움직이므로 동시에 일어나도 서로 덮어쓰지 않는다.
[DisallowMultipleComponent]
public class CardMotion : MonoBehaviour
{
    private enum Mode { None, Shake, Pulse }

    // 원래 위치를 (0,0)으로 봤을 때 흔들릴 정사각형의 반지름(월드 단위).
    [SerializeField] private float shakeRange = 0.1f;
    // 한 점에서 다음 점까지 옮겨 가는 시간(초).
    [SerializeField] private float shakeInterval = 0.05f;
    [SerializeField] private float pulseMinScale = 0.95f;
    [SerializeField] private float pulseMaxScale = 1.05f;
    // 작을수록 빨리 커졌다 작아진다.
    [SerializeField] private float pulseSmoothTime = 0.2f;

    // 목표 크기에 이만큼 가까워지면 반대쪽으로 방향을 바꾼다.
    private const float PulseTurnThreshold = 0.005f;

    private Transform _target;
    private Vector3 _restPosition;
    private Vector3 _restScale;
    private Mode _mode = Mode.None;
    private Coroutine _routine;

    public static CardMotion Attach(GameObject root, Transform target)
    {
        CardMotion motion = root.GetComponent<CardMotion>();
        if (motion == null) motion = root.AddComponent<CardMotion>();
        motion._target = target;
        motion._restPosition = target.localPosition;
        motion._restScale = target.localScale;
        return motion;
    }

    // 이미 같은 연출 중이면 아무 일도 하지 않으므로, 매 턴 다시 불러도 끊기지 않는다.
    public void Shake() => Play(Mode.Shake);
    public void Pulse() => Play(Mode.Pulse);

    public void Stop()
    {
        if (_routine != null) StopCoroutine(_routine);
        _routine = null;
        _mode = Mode.None;
        if (_target == null) return;
        _target.localPosition = _restPosition;
        _target.localScale = _restScale;
    }

    // 풀에 반납되면 코루틴이 끊긴다. 다음 카드로 재사용될 때 남지 않게 되돌려 둔다.
    private void OnDisable() => Stop();

    private void Play(Mode mode)
    {
        if (_mode == mode || !isActiveAndEnabled) return;
        Stop();
        _mode = mode;
        _routine = StartCoroutine(mode == Mode.Shake ? ShakeRoutine() : PulseRoutine());
    }

    private IEnumerator ShakeRoutine()
    {
        while (true)
        {
            Vector3 from = _target.localPosition;
            Vector3 to = _restPosition + RandomLocalOffset();
            float elapsed = 0f;
            while (elapsed < shakeInterval)
            {
                yield return null;
                elapsed += Time.deltaTime;
                _target.localPosition = Vector3.Lerp(from, to, elapsed / shakeInterval);
            }
            // shakeInterval이 0 이하여도 한 프레임은 쉬게 해 무한 루프를 막는다.
            if (shakeInterval <= 0f)
            {
                _target.localPosition = to;
                yield return null;
            }
        }
    }

    // shakeRange는 월드 단위이므로 카드 루트의 스케일만큼 나눠 로컬 값으로 바꾼다.
    private Vector3 RandomLocalOffset()
    {
        Vector3 scale = _target.parent.lossyScale;
        return new Vector3(
            scale.x != 0f ? Random.Range(-shakeRange, shakeRange) / scale.x : 0f,
            scale.y != 0f ? Random.Range(-shakeRange, shakeRange) / scale.y : 0f,
            0f);
    }

    private IEnumerator PulseRoutine()
    {
        float factor = 1f;
        float velocity = 0f;
        float goal = pulseMaxScale;
        while (true)
        {
            yield return null;
            factor = Mathf.SmoothDamp(factor, goal, ref velocity, pulseSmoothTime);
            _target.localScale = new Vector3(_restScale.x * factor, _restScale.y * factor, _restScale.z);
            if (Mathf.Abs(goal - factor) <= PulseTurnThreshold)
                goal = goal == pulseMaxScale ? pulseMinScale : pulseMaxScale;
        }
    }
}
