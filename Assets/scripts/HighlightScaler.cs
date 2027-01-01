using System.Collections;
using UnityEngine;

// highlight된 동안 오브젝트를 highlightScale배로 키웠다가, 풀리면 원래 크기로 되돌린다(damped motion).
// CardVisual/RewardDisplay가 Attach로 자기 루트에 붙여 쓴다. 프리팹에 미리 붙여두면 그 인스펙터 값을 쓴다.
//
// 절대 크기를 기억해 두고 덮어쓰지 않고, 매 프레임 "이번에 변한 배율"만 localScale에 곱한다. 그래서 다른
// 로직이 도중에 localScale에 배율을 곱해도(CardVisual.SetSize 등) 서로 덮어쓰지 않고 함께 적용된다.
// 단, localScale에 절대값을 대입하는 코드는 highlight 배율까지 지우므로 highlight 전에 하거나 Factor를 곱해야 한다.
[DisallowMultipleComponent]
public class HighlightScaler : MonoBehaviour
{
    [SerializeField] private float highlightScale = 1.1f;
    // 목표 배율에 도달하기까지 대략 걸리는 시간(초). 작을수록 빠르다.
    [SerializeField] private float smoothTime = 0.08f;

    private const float SettleThreshold = 0.0005f;

    private float _target = 1f;
    private float _velocity;
    private Coroutine _routine;

    // 지금 localScale에 곱해져 있는 highlight 배율(1 = 원래 크기).
    public float Factor { get; private set; } = 1f;

    public static HighlightScaler Attach(GameObject root)
    {
        HighlightScaler scaler = root.GetComponent<HighlightScaler>();
        return scaler != null ? scaler : root.AddComponent<HighlightScaler>();
    }

    // 움직이는 도중에 다시 불려도 현재 크기와 속도에서 그대로 이어진다.
    public void SetHighlighted(bool highlighted)
    {
        _target = highlighted ? highlightScale : 1f;
        StartIfNeeded();
    }

    // 비활성 상태에서는 코루틴을 시작할 수 없다(DeckDisplay는 아직 숨겨진 행의 카드를 먼저 select하고
    // 나서 켠다). 그동안 바뀐 목표는 켜지는 시점에 이어서 적용한다.
    private void OnEnable() => StartIfNeeded();

    // 비활성화되면 코루틴이 끊기므로, 중간 크기로 남지 않게 목표 배율로 바로 맞춘다.
    private void OnDisable()
    {
        if (_routine != null) StopCoroutine(_routine);
        Finish();
    }

    private void StartIfNeeded()
    {
        if (_routine != null || Factor == _target || !isActiveAndEnabled) return;
        _routine = StartCoroutine(ScaleRoutine());
    }

    private IEnumerator ScaleRoutine()
    {
        while (Mathf.Abs(_target - Factor) > SettleThreshold || Mathf.Abs(_velocity) > SettleThreshold)
        {
            // 첫 프레임은 기다렸다가 움직인다 — SetHighlighted를 부른 쪽의 배치 계산이 끝난 뒤에 커지게 한다.
            yield return null;
            ApplyFactor(Mathf.SmoothDamp(Factor, _target, ref _velocity, smoothTime));
        }
        Finish();
    }

    private void Finish()
    {
        ApplyFactor(_target);
        _velocity = 0f;
        _routine = null;
    }

    private void ApplyFactor(float factor)
    {
        if (factor == Factor) return;
        float ratio = factor / Factor;
        Vector3 scale = transform.localScale;
        transform.localScale = new Vector3(scale.x * ratio, scale.y * ratio, scale.z);
        Factor = factor;
    }
}
