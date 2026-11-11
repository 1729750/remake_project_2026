// 유니티 없이 Assets/ 밑의 .asset(YAML)을 직접 읽어 CardDefinition/적 CharacterData/AI를 만든다.
// 카드 수치를 에셋에서 고치면 다시 실행만 하면 반영된다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;

public class EnemySpec
{
    public string Name;
    public int MaxHealth;
    public List<string> Cards = new List<string>();
    public string AiClass; // null이면 BattleManager의 기본 AI(DefaultEnemyAI)
}

public static class AssetDb
{
    public static readonly Dictionary<string, CardDefinition> Cards = new Dictionary<string, CardDefinition>();
    public static readonly Dictionary<string, EnemySpec> Enemies = new Dictionary<string, EnemySpec>();
    private static readonly Dictionary<string, string> GuidToPath = new Dictionary<string, string>();

    public static void Load(string assetsRoot)
    {
        foreach (string meta in Directory.EnumerateFiles(assetsRoot, "*.asset.meta", SearchOption.AllDirectories))
        {
            Match m = Regex.Match(File.ReadAllText(meta), @"guid: (\w+)");
            if (m.Success) GuidToPath[m.Groups[1].Value] = meta.Substring(0, meta.Length - 5);
        }

        foreach (string path in GuidToPath.Values)
        {
            string text = File.ReadAllText(path);
            if (text.Contains("::CardDefinition")) LoadCard(path, text);
        }
        foreach (string path in GuidToPath.Values)
        {
            string text = File.ReadAllText(path);
            if (text.Contains("::CharacterData")) LoadEnemy(path, text);
        }
    }

    private static void LoadCard(string path, string text)
    {
        string name = Regex.Match(text, @"m_Name: (.+)").Groups[1].Value.Trim();
        int cooldown = int.Parse(Regex.Match(text, @"\n  cooldown: (-?\d+)").Groups[1].Value);
        int cost = int.Parse(Regex.Match(text, @"\n  cost: (-?\d+)").Groups[1].Value);
        int cardType = int.Parse(Regex.Match(text, @"\n  cardType: (\d+)").Groups[1].Value);

        var effects = new List<CardEffect>();
        foreach (Match em in Regex.Matches(text,
                     @"_effectType: (\d+)\s+_magnitude: (-?\d+)\s+_target: (\d+)(?:\s+appliedCategory: (\d+))?"))
        {
            var effect = new Effect((EffectType)int.Parse(em.Groups[1].Value), int.Parse(em.Groups[2].Value));
            var cardEffect = new CardEffect(effect, (EffectTarget)int.Parse(em.Groups[3].Value));
            if (em.Groups[4].Success) cardEffect.SetAppliedCategory((EffectCategory)int.Parse(em.Groups[4].Value));
            effects.Add(cardEffect);
        }

        CardDefinition def = CardDefinition.Create(cooldown, cost, effects.ToArray(), null);
        SetField(def, "cardType", (CardType)cardType);
        def.name = name;
        Cards[name] = def;
    }

    private static void LoadEnemy(string path, string text)
    {
        var spec = new EnemySpec
        {
            Name = Path.GetFileNameWithoutExtension(path),
            MaxHealth = int.Parse(Regex.Match(text, @"maxHealth: (\d+)").Groups[1].Value),
        };
        foreach (Match cm in Regex.Matches(text, @"- \{fileID: 11400000, guid: (\w+)"))
            if (GuidToPath.TryGetValue(cm.Groups[1].Value, out string cardPath))
                spec.Cards.Add(Regex.Match(File.ReadAllText(cardPath), @"m_Name: (.+)").Groups[1].Value.Trim());

        Match ai = Regex.Match(text, @"enemyAI: \{fileID: \d+, guid: (\w+)");
        if (ai.Success && GuidToPath.TryGetValue(ai.Groups[1].Value, out string aiPath))
            spec.AiClass = Regex.Match(File.ReadAllText(aiPath), @"Assembly-CSharp::(\w+)").Groups[1].Value;
        Enemies[spec.Name] = spec;
    }

    // 전투마다 새로 복제한 덱(강화 상태/런타임 상태가 전투 간에 새지 않게).
    public static CardDefinition[] BuildDeck(IEnumerable<string> cardNames) =>
        cardNames.Select(n =>
        {
            if (!Cards.TryGetValue(n, out var d)) throw new Exception($"알 수 없는 카드: {n}");
            CardDefinition clone = d.Clone();
            clone.name = n;
            return clone;
        }).ToArray();

    public static void AddCard(string name, int cooldown, int cost, CardType cardType,
        params (EffectType type, int magnitude, EffectTarget target, EffectCategory category)[] effects)
    {
        var list = effects.Select(e =>
        {
            var ce = new CardEffect(new Effect(e.type, e.magnitude), e.target);
            ce.SetAppliedCategory(e.category);
            return ce;
        }).ToArray();
        CardDefinition def = CardDefinition.Create(cooldown, cost, list, null);
        SetField(def, "cardType", cardType);
        def.name = name;
        Cards[name] = def;
    }

    public static EnemyAIBehavior CreateAi(string className)
    {
        Type type = typeof(EnemyAIBehavior).Assembly.GetType(className ?? "DefaultEnemyAI")
                    ?? throw new Exception($"알 수 없는 AI: {className}");
        return (EnemyAIBehavior)Activator.CreateInstance(type);
    }

    public static void SetField(object target, string field, object value)
    {
        FieldInfo f = null;
        for (Type t = target.GetType(); t != null && f == null; t = t.BaseType)
            f = t.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (f == null) throw new Exception($"{target.GetType().Name}.{field} 필드가 없다");
        f.SetValue(target, value);
    }
}
