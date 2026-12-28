// 링크된 게임 코드가 컴파일되도록 UnityEngine API 중 실제로 쓰는 부분만 흉내 낸 최소 대역.
// 화면/사운드 관련은 전부 아무 일도 하지 않는다.
using System;
using System.Collections;
using System.Collections.Generic;

namespace UnityEngine
{
    [AttributeUsage(AttributeTargets.Field)] public sealed class SerializeField : Attribute { }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class TooltipAttribute : Attribute { public TooltipAttribute(string tooltip) { } }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class CreateAssetMenuAttribute : Attribute
    {
        public string fileName { get; set; }
        public string menuName { get; set; }
        public int order { get; set; }
    }

    public class Object
    {
        public string name { get; set; } = "";
    }

    public class ScriptableObject : Object
    {
        public static T CreateInstance<T>() where T : ScriptableObject, new() => new T();
    }

    public class Sprite : Object { }

    public class SpriteRenderer : Object { }

    public class Transform : IEnumerable
    {
        public Vector3 position;
        public Vector3 localPosition;
        public void SetParent(Transform parent, bool worldPositionStays = true) { }
        public IEnumerator GetEnumerator() { yield break; }
    }

    public class GameObject : Object
    {
        public Transform transform { get; } = new Transform();
        public bool activeSelf { get; private set; } = true;
        public void SetActive(bool active) => activeSelf = active;
        public T GetComponent<T>() where T : class => null;
        public T AddComponent<T>() where T : class, new() => new T();
    }

    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
        public static Vector2 zero => new Vector2(0, 0);
    }

    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 zero => new Vector3(0, 0, 0);
        public static Vector3 one => new Vector3(1, 1, 1);
    }

    public static class Debug
    {
        public static void Log(object message) { }
        public static void LogWarning(object message) { }
        public static void LogError(object message) { }
    }

    // 시뮬레이터가 직접 시계를 돌린다(BattleManager.Run).
    public static class Time
    {
        public static float time;
        public static float deltaTime;
        public static int frameCount;
    }

    public static class Random
    {
        private static System.Random _rng = new System.Random();
        public static void InitState(int seed) => _rng = new System.Random(seed);
        // Unity와 동일: int 버전은 max 미포함, float 버전은 max 포함.
        public static int Range(int minInclusive, int maxExclusive) =>
            maxExclusive <= minInclusive ? minInclusive : _rng.Next(minInclusive, maxExclusive);
        public static float Range(float min, float max) => min + (float)_rng.NextDouble() * (max - min);
        public static float value => (float)_rng.NextDouble();
    }

    public static class Mathf
    {
        public static int Min(int a, int b) => a < b ? a : b;
        public static float Min(float a, float b) => a < b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static float Max(float a, float b) => a > b ? a : b;
        public static int Abs(int a) => Math.Abs(a);
        public static float Abs(float a) => Math.Abs(a);
        public static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        public static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        public static float Clamp01(float v) => Clamp(v, 0f, 1f);
        public static float Exp(float f) => (float)Math.Exp(f);
        public static int CeilToInt(float f) => (int)Math.Ceiling(f);
        public static int FloorToInt(float f) => (int)Math.Floor(f);
        public static int RoundToInt(float f) => (int)Math.Round(f); // Unity도 은행원 반올림
        public static bool Approximately(float a, float b) =>
            Math.Abs(b - a) < Math.Max(1E-06f * Math.Max(Math.Abs(a), Math.Abs(b)), float.Epsilon * 8f);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float SmoothStep(float from, float to, float t)
        {
            t = Clamp01(t);
            t = -2f * t * t * t + 3f * t * t;
            return to * t + from * (1f - t);
        }
    }
}
