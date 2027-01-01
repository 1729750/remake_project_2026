// 링크된 게임 코드가 참조하지만 시뮬레이션에는 필요 없는(화면/사운드) 게임 클래스들의 빈 대역.
using System.Collections.Generic;
using UnityEngine;

public class CardVisual
{
    public void SetCardDefinition(CardDefinition definition) { }
    public void SetCostText(string text) { }
    public void SetCooldownText(string text) { }
    public void RefreshEffectDisplays(List<CardEffect> effects) { }
    public void SetUnplayable(bool unplayable) { }
    public void SetSelected(bool selected) { }
    public void SetFace(bool front) { }
    public void SetLayer(string sortingLayerName) { }
    public void SetSize(Vector2 size) { }
    public void MoveTo(Vector3 position, float duration = 0.3f) { }
    public void PlayShake() { }
    public void PlayPulse() { }
    public void StopMotion() { }
    public void StrikeTo(Vector3 targetPosition, System.Action onArrived) { }
    public Vector2 GetBackgroundSize() => Vector2.zero;
    public SpriteRenderer GetBackgroundRenderer() => null;
    public void ResetForReuse() { }
    public void SetPopupManager(PopupManager popupManager) { }
}

// 시뮬레이션에는 마우스 입력이 없으므로 이벤트는 절대 발생하지 않는다.
public class PointerTarget
{
#pragma warning disable CS0067
    public event System.Action<PointerTarget> Clicked;
#pragma warning restore CS0067
    public static PointerTarget Attach(GameObject root, SpriteRenderer area) => new PointerTarget();
}

public class PopupManager { }

public class GameObjectPool
{
    public GameObject Get() => new GameObject();
    public void Release(GameObject obj) { }
    public void ReleaseAll() { }
}

public class SoundManager
{
    // 항상 null → 링크된 코드의 SoundManager.Instance?.Play(...)가 전부 무시된다.
    public static SoundManager Instance => null;
    public void Play(EffectSound sound) { }
}
