// 사용법 (Tools/BalanceSim에서):
//   dotnet run -c Release -- matrix [N] [playerAI]   플레이어 시작 덱(+AI) vs 모든 적, 적마다 N판
//   dotnet run -c Release -- ai [N]                  같은 덱끼리 AI 성향만 바꿔 맞붙이기
//   dotnet run -c Release -- duel <적A> <적B> [N]    적 데이터끼리 맞붙이기
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

public static class Program
{
    // SinglePlayMode 씬의 PlayerManager.deck / maxHealth.
    private static readonly string[] PlayerDeck =
        { "attack", "attack-medium", "attack-big", "attack-medium", "defense", "defense-buff", "defense-medium", "defense" };
    private const int PlayerHealth = 100;
    private const int MaxTurns = 200;

    public static int Main(string[] args)
    {
        string assets = FindAssets();
        AssetDb.Load(assets);
        UnityEngine.Random.InitState(12345);

        string mode = args.Length > 0 ? args[0] : "matrix";
        int n = args.Length > 1 && int.TryParse(args[1], out int parsed) ? parsed : 200;
        switch (mode)
        {
            case "matrix":
                AddTrialCards();
                Trials.Clear();
                foreach (EnemySpec trial in TrialSpecs()) Trials[trial.Name] = trial;
                Matrix(n, args.Length > 2 ? args[2] : null);
                break;
            case "tune":
                AddTrialCards();
                Trials.Clear();
                foreach (EnemySpec trial in TrialSpecs()) Trials[trial.Name] = trial;
                Tune(n, args.Length > 2 ? args[2] : null);
                break;
            case "venom":
                VenomSweep(n);
                break;
            case "exp":
                Experiment(n);
                break;
            case "ai":
                AiMatrix(n, args.Length > 2 ? args[2] : null);
                break;
            case "duel":
                Duel(args[1], args[2], args.Length > 3 ? int.Parse(args[3]) : 200);
                break;
            case "cards":
                foreach (var kv in AssetDb.Cards.OrderBy(k => k.Key))
                    Console.WriteLine($"{kv.Key,-20} cost {kv.Value.GetCost()} cd {kv.Value.GetCooldown()} {kv.Value.GetCardType()} " +
                                      string.Join(", ", kv.Value.GetEffects().Select(e => $"{e.GetEffect().GetEffectType()} {e.GetEffect().GetMagnitude()}→{e.GetEffectTarget()}")));
                break;
        }
        return 0;
    }

    // 시험 중인 적 덱. 확정되면 에셋으로 옮기고 여기서 지운다.
    private static IEnumerable<EnemySpec> TrialSpecs()
    {
        // 예: yield return Spec("BurnEnemy~a", 80, "DebuffEnemyAI", "attack", "slow-burn*2", "defense*2");
        yield break;
    }

    // 시험용 신규 카드(에셋 없이 시뮬레이터에만 존재). 확정되면 에셋으로 만든다.
    private static void AddTrialCards()
    {
        // 예: AssetDb.AddCard("toxic-needle", cooldown: 2, cost: 1, CardType.Instant,
        //         (EffectType.VenomousAttack, 4, EffectTarget.Opponent, EffectCategory.Instant));
    }

    private static double Target(string name) => name.StartsWith("Weak") ? 0.75 : name.StartsWith("sample") ? 0.85 : 0.5;

    // 덱은 그대로 두고 체력만 이분 탐색해 플레이어 대역 AI들의 평균 승률을 Target에 맞춘다.
    private static void Tune(int n, string filter)
    {
        Console.WriteLine($"체력 튜닝 — 대역 AI 평균 승률을 목표에 맞춤 (단계마다 대역별 {n}판)");
        foreach (EnemySpec e in Trials.Values.OrderBy(e => e.Name))
        {
            if (filter != null && !e.Name.Contains(filter)) continue;
            double target = Target(e.Name);
            int lo = 20, hi = 260;
            while (hi - lo > 5)
            {
                int mid = (lo + hi) / 2;
                double win = PlayerProxies.Average(p => Fight(PlayerDeck, PlayerHealth, p, e.Cards.ToArray(), mid, e.AiClass, n).AWins / (double)n);
                if (win > target) lo = mid; else hi = mid;
            }
            int hp = (lo + hi) / 2 / 5 * 5;
            string line = $"{e.Name,-22}목표 {target * 100,3:F0}% → HP {hp,3} (원래 {e.MaxHealth,3})  ";
            foreach (string proxy in PlayerProxies)
            {
                Result r = Fight(PlayerDeck, PlayerHealth, proxy, e.Cards.ToArray(), hp, e.AiClass, n * 2);
                var t = r.Turns.OrderBy(x => x).ToList();
                line += $"| {proxy.Replace("EnemyAI", ""),-9} {100.0 * r.AWins / r.N,3:F0}% {t[t.Count / 2],3}t ({t[t.Count / 10]}~{t[t.Count * 9 / 10]}) ";
            }
            Console.WriteLine(line);
        }
    }

    private static string FindAssets()
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !Directory.Exists(Path.Combine(dir, "Assets", "scripts")))
            dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir ?? throw new Exception("Assets 폴더를 못 찾음"), "Assets");
    }

    public class Result
    {
        public readonly List<int> Turns = new List<int>();
        public int AWins, BWins, Draws;
        public double ADmgTaken, BDmgTaken, ABlocked, BBlocked, AAttacks, BAttacks, ACards, BCards, AGuard, BGuard;
        public int N => AWins + BWins + Draws;

        public string Summary()
        {
            var t = Turns.OrderBy(x => x).ToList();
            int Pct(double p) => t.Count == 0 ? 0 : t[Math.Min(t.Count - 1, (int)(p * t.Count))];
            return $"A승 {100.0 * AWins / N,5:F1}%  B승 {100.0 * BWins / N,5:F1}%  무 {Draws,3} | 턴 평균 {t.Average(),5:F1} 중앙 {Pct(0.5),3} (p10 {Pct(0.1),3}~p90 {Pct(0.9),3})" +
                   $" | 받은피해 A {ADmgTaken / N,5:F0} B {BDmgTaken / N,5:F0}  막음 A {ABlocked / N,4:F0} B {BBlocked / N,4:F0}" +
                   $"  공격카드 A {AAttacks / N,4:F1} B {BAttacks / N,4:F1}  가드턴 A {AGuard / N,4:F1} B {BGuard / N,4:F1}";
        }
    }

    public static Result Fight(string[] deckA, int hpA, string aiA, string[] deckB, int hpB, string aiB, int n)
    {
        var r = new Result();
        for (int i = 0; i < n; i++)
        {
            var a = new CharacterManager("A");
            var b = new CharacterManager("B");
            var battle = new BattleManager(a, b);
            a.CharacterInit(AssetDb.BuildDeck(deckA), hpA, AssetDb.CreateAi(aiA));
            b.CharacterInit(AssetDb.BuildDeck(deckB), hpB, AssetDb.CreateAi(aiB));
            battle.Run(MaxTurns);

            if (battle.Loser == null) r.Draws++;
            else if (battle.Loser == b) r.AWins++;
            else r.BWins++;
            r.Turns.Add(battle.Turns);
            r.ADmgTaken += a.StatDamageTaken; r.BDmgTaken += b.StatDamageTaken;
            r.ABlocked += a.StatBlocked; r.BBlocked += b.StatBlocked;
            r.AAttacks += a.StatAttackCardsPlayed; r.BAttacks += b.StatAttackCardsPlayed;
            r.ACards += a.StatCardsPlayed; r.BCards += b.StatCardsPlayed;
            r.AGuard += a.StatGuardTurns; r.BGuard += b.StatGuardTurns;
        }
        return r;
    }

    // A = 플레이어 시작 덱, B = 적. 플레이어 대역 AI 여러 개로 각각 돌려 한 줄에 요약한다.
    private static readonly string[] PlayerProxies = { "DefaultEnemyAI", "OffensiveEnemyAI" };

    // 에셋을 고치기 전에 덱/체력/AI를 시험해 보기 위한 덮어쓰기(이름이 같으면 에셋 대신 이걸 쓴다).
    // 형식: 이름 → (체력, AI 클래스, "카드×개수" 목록)
    public static readonly Dictionary<string, EnemySpec> Trials = new Dictionary<string, EnemySpec>();

    private static EnemySpec Spec(string name, int hp, string ai, params string[] cards)
    {
        var spec = new EnemySpec { Name = name, MaxHealth = hp, AiClass = ai };
        foreach (string entry in cards)
        {
            string[] parts = entry.Split('*');
            int count = parts.Length > 1 ? int.Parse(parts[1]) : 1;
            for (int i = 0; i < count; i++) spec.Cards.Add(parts[0]);
        }
        return spec;
    }

    private static void Matrix(int n, string filter)
    {
        Console.WriteLine($"플레이어(시작 덱, HP {PlayerHealth}) vs 적 — 적마다 대역 AI별 {n}판. 칸 = 플레이어 승률 / 턴 중앙(p10~p90)");
        Console.WriteLine($"{"",-22}{"",-8}{"",-19}" + string.Join("", PlayerProxies.Select(p => $"{p,-34}")));
        var all = AssetDb.Enemies.Values.Where(e => !Trials.ContainsKey(e.Name)).Concat(Trials.Values);
        foreach (EnemySpec e in all.OrderBy(e => e.Name))
        {
            if (filter != null && !e.Name.Contains(filter)) continue;
            string line = $"{e.Name,-22}HP {e.MaxHealth,3}  {e.AiClass ?? "(Default)",-19}";
            foreach (string proxy in PlayerProxies)
            {
                Result r = Fight(PlayerDeck, PlayerHealth, proxy, e.Cards.ToArray(), e.MaxHealth, e.AiClass, n);
                var t = r.Turns.OrderBy(x => x).ToList();
                string cell = $"{100.0 * r.AWins / r.N,3:F0}% {t[t.Count / 2],3}t ({t[t.Count / 10]}~{t[t.Count * 9 / 10]})" + (r.Draws > 0 ? $" 무{r.Draws}" : "");
                line += $"{cell,-34}";
            }
            Console.WriteLine(line);
        }
    }

    private static void AiMatrix(int n, string filter)
    {
        string[] ais = { "DefaultEnemyAI", "AggressiveEnemyAI", "DefenseEnemyAI", "OffensiveEnemyAI", "FortressEnemyAI" };
        ais = ais.Where(a => typeof(EnemyAIBehavior).Assembly.GetType(a) != null).ToArray();
        Console.WriteLine($"플레이어 시작 덱 미러전 — 조합마다 {n}판 (행=A, 열=B)");
        foreach (string a in ais)
            foreach (string b in ais)
            {
                if (filter != null && !a.Contains(filter) && !b.Contains(filter)) continue;
                Result r = Fight(PlayerDeck, PlayerHealth, a, PlayerDeck, PlayerHealth, b, n);
                Console.WriteLine($"{a,-18} vs {b,-18} {r.Summary()}");
            }
    }

    // 카드 수치 가설 실험: 메모리 안의 카드만 고쳐서(에셋은 그대로) 성향별 AI 대결과 적 대결을 다시 돌린다.
    private static void Experiment(int n)
    {
        var pairs = new[]
        {
            ("DefaultEnemyAI", "DefaultEnemyAI"), ("OffensiveEnemyAI", "OffensiveEnemyAI"), ("FortressEnemyAI", "FortressEnemyAI"),
            ("FortressEnemyAI", "OffensiveEnemyAI"), ("FortressEnemyAI", "AggressiveEnemyAI"), ("DefaultEnemyAI", "AggressiveEnemyAI"),
        };
        void Run(string label)
        {
            Console.WriteLine($"── {label}");
            foreach (var (a, b) in pairs)
            {
                Result r = Fight(PlayerDeck, PlayerHealth, a, PlayerDeck, PlayerHealth, b, n);
                var t = r.Turns.OrderBy(x => x).ToList();
                Console.WriteLine($"   {a,-18} vs {b,-18} A승 {100.0 * r.AWins / r.N,5:F1}%  턴 중앙 {t[t.Count / 2],3} (p10 {t[t.Count / 10]}~p90 {t[t.Count * 9 / 10]})");
            }
        }
        void SetCost(string card, int cost) => AssetDb.SetField(AssetDb.Cards[card], "cost", cost);

        Run("현재");
        SetCost("defense", 2); SetCost("defense-medium", 5);
        Run("defense 3→2, defense-medium 6→5");
    }

    // 독 너프 후 venomous-fang 수치 탐색: (공격력, 코스트, 쿨다운) × VenomEnemy 체력. 에셋은 그대로.
    private static void VenomSweep(int n)
    {
        EnemySpec venom = AssetDb.Enemies["VenomEnemy"];
        string ai = Environment.GetEnvironmentVariable("VENOM_AI") ?? venom.AiClass;
        CardDefinition fang = AssetDb.Cards["venomous-fang"];
        void SetFang(int mag, int cost, int cd)
        {
            AssetDb.SetField(fang, "cost", cost);
            AssetDb.SetField(fang, "cooldown", cd);
            foreach (CardEffect ce in fang.GetEffects())
            {
                AssetDb.SetField(ce.GetEffect(), "_magnitude", mag);
                // FANG_TYPE=Attack이면 독 없는 일반 공격으로 바꿔, 독의 가치를 일반 공격력으로 환산해 본다.
                if (Environment.GetEnvironmentVariable("FANG_TYPE") is string t)
                    AssetDb.SetField(ce.GetEffect(), "_effectType", Enum.Parse<EffectType>(t));
            }
        }
        Console.WriteLine($"VenomEnemy({ai}) — 칸 = 플레이어 승률 / 턴 중앙 (대역별 {n}판)");
        var configs = new List<(int mag, int cost, int cd)>();
        foreach (string arg in Environment.GetEnvironmentVariable("FANGS")?.Split(';') ?? new[] { "6,3,3" })
        {
            int[] v = arg.Split(',').Select(int.Parse).ToArray();
            configs.Add((v[0], v[1], v[2]));
        }
        int[] hps = (Environment.GetEnvironmentVariable("HPS") ?? "55,70,85").Split(',').Select(int.Parse).ToArray();
        foreach (var (mag, cost, cd) in configs)
            foreach (int hp in hps)
            {
                SetFang(mag, cost, cd);
                string line = $"fang 공격 {mag,2} 코스트 {cost} 쿨 {cd} | HP {hp,3} ";
                double avg = 0;
                foreach (string proxy in PlayerProxies)
                {
                    Result r = Fight(PlayerDeck, PlayerHealth, proxy, venom.Cards.ToArray(), hp, ai, n);
                    var t = r.Turns.OrderBy(x => x).ToList();
                    avg += r.AWins / (double)r.N / PlayerProxies.Length;
                    line += $"| {proxy.Replace("EnemyAI", ""),-9} {100.0 * r.AWins / r.N,3:F0}% {t[t.Count / 2],3}t ";
                }
                Console.WriteLine(line + $"| 평균 {avg * 100:F0}%");
            }
    }

    private static void Duel(string ea, string eb, int n)
    {
        EnemySpec a = AssetDb.Enemies[ea], b = AssetDb.Enemies[eb];
        Console.WriteLine($"{ea} vs {eb}: {Fight(a.Cards.ToArray(), a.MaxHealth, a.AiClass, b.Cards.ToArray(), b.MaxHealth, b.AiClass, n).Summary()}");
    }
}
