using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace JueMingR.Features.WeaponStats
{
    public struct ZenithTierInfo
    {
        public readonly int Tier;
        public readonly int Value;
        public readonly int ItemId;
        public readonly string Name;

        public ZenithTierInfo(int tier, int value, int itemId, string name)
        {
            Tier = tier;
            Value = value;
            ItemId = itemId;
            Name = name;
        }
    }

    public static class Zenith2048Catalog
    {
        public static readonly ZenithTierInfo[] Tiers =
        {
            new ZenithTierInfo(1, 2, 3507, "铜短剑"),
            new ZenithTierInfo(2, 4, 65, "星怒"),
            new ZenithTierInfo(3, 8, 1123, "养蜂人"),
            new ZenithTierInfo(4, 16, 989, "附魔剑"),
            new ZenithTierInfo(5, 32, 3018, "种子弯刀"),
            new ZenithTierInfo(6, 64, 1826, "无头骑士剑"),
            new ZenithTierInfo(7, 128, 2880, "波涌之刃"),
            new ZenithTierInfo(8, 256, 757, "泰拉刃"),
            new ZenithTierInfo(9, 512, 3065, "狂星之怒"),
            new ZenithTierInfo(10, 1024, 3063, "彩虹猫之刃"),
            new ZenithTierInfo(11, 2048, 4956, "天顶剑")
        };

        public static ZenithTierInfo GetByTier(int tier)
        {
            if (tier <= 1) return Tiers[0];
            if (tier <= Tiers.Length) return Tiers[tier - 1];
            int val = 1 << Math.Min(30, tier);
            return new ZenithTierInfo(tier, val, 4956, "天顶剑+");
        }
    }

    // Core 4x4 Zenith Sword 2048 engine with 1-step undo and cell pop animation timers.
    public sealed class Zenith2048Game
    {
        public const int Size = 4;

        private readonly Random rng = new Random();
        private readonly int[,] undoBoard = new int[Size, Size];
        private int undoScore;
        private int undoBestTier;
        private int undoMoves;
        private bool undoWon;

        public readonly int[,] Board = new int[Size, Size];
        public readonly float[,] PopTimer = new float[Size, Size];
        public int Score { get; private set; }
        public int BestTierInRun { get; private set; }
        public int MoveCount { get; private set; }
        public bool Won { get; private set; }
        public bool JustWon { get; set; }
        public bool GameOver { get; private set; }
        public bool CanUndo { get; private set; }
        public int LastMergeGain { get; private set; }

        public Zenith2048Game()
        {
            Reset();
        }

        public void Reset()
        {
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    Board[x, y] = 0;
                    PopTimer[x, y] = 0f;
                }
            }
            Score = 0;
            BestTierInRun = 0;
            MoveCount = 0;
            Won = false;
            JustWon = false;
            GameOver = false;
            CanUndo = false;
            LastMergeGain = 0;

            SpawnRandomTile();
            SpawnRandomTile();
        }

        public bool Undo()
        {
            if (!CanUndo) return false;
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    Board[x, y] = undoBoard[x, y];
                    PopTimer[x, y] = 0f;
                }
            }
            Score = undoScore;
            BestTierInRun = undoBestTier;
            MoveCount = undoMoves;
            Won = undoWon;
            GameOver = false;
            CanUndo = false;
            LastMergeGain = 0;
            return true;
        }

        // dir: 0 = Up, 1 = Down, 2 = Left, 3 = Right
        public bool Move(int dir)
        {
            if (GameOver) return false;

            var backup = new int[Size, Size];
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    backup[x, y] = Board[x, y];
                }
            }
            int prevScore = Score;
            int prevBest = BestTierInRun;
            int prevMoves = MoveCount;
            bool prevWon = Won;

            bool moved = false;
            int gainTotal = 0;
            var line = new int[Size];
            var outLine = new int[Size];
            var merged = new bool[Size];

            for (int i = 0; i < Size; i++)
            {
                for (int j = 0; j < Size; j++)
                {
                    line[j] = ReadLineCell(i, j, dir);
                    outLine[j] = 0;
                    merged[j] = false;
                }

                int write = 0;
                for (int read = 0; read < Size; read++)
                {
                    int val = line[read];
                    if (val == 0) continue;

                    if (write > 0 && outLine[write - 1] == val && !merged[write - 1])
                    {
                        int nextTier = val + 1;
                        outLine[write - 1] = nextTier;
                        merged[write - 1] = true;
                        gainTotal += (1 << Math.Min(29, nextTier));
                        if (nextTier > BestTierInRun) BestTierInRun = nextTier;
                        if (nextTier >= 11 && !Won)
                        {
                            Won = true;
                            JustWon = true;
                        }
                    }
                    else
                    {
                        outLine[write] = val;
                        write++;
                    }
                }

                for (int j = 0; j < Size; j++)
                {
                    if (line[j] != outLine[j]) moved = true;
                    WriteLineCell(i, j, dir, outLine[j], merged[j]);
                }
            }

            if (!moved) return false;

            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    undoBoard[x, y] = backup[x, y];
                }
            }
            undoScore = prevScore;
            undoBestTier = prevBest;
            undoMoves = prevMoves;
            undoWon = prevWon;
            CanUndo = true;

            Score += gainTotal;
            LastMergeGain = gainTotal;
            MoveCount++;

            SpawnRandomTile();
            GameOver = !CanAnyMove();
            return true;
        }

        public void TickAnimations(float dt)
        {
            if (dt <= 0f) return;
            float decay = dt * 4.5f;
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    if (PopTimer[x, y] > 0f)
                    {
                        PopTimer[x, y] -= decay;
                        if (PopTimer[x, y] < 0f) PopTimer[x, y] = 0f;
                    }
                }
            }
        }

        private int ReadLineCell(int i, int j, int dir)
        {
            switch (dir)
            {
                case 0: return Board[i, j];               // Up
                case 1: return Board[i, Size - 1 - j];    // Down
                case 2: return Board[j, i];               // Left
                default: return Board[Size - 1 - j, i];   // Right
            }
        }

        private void WriteLineCell(int i, int j, int dir, int val, bool didMerge)
        {
            int x, y;
            switch (dir)
            {
                case 0: x = i; y = j; break;
                case 1: x = i; y = Size - 1 - j; break;
                case 2: x = j; y = i; break;
                default: x = Size - 1 - j; y = i; break;
            }
            Board[x, y] = val;
            if (didMerge) PopTimer[x, y] = 1.0f;
        }

        private void SpawnRandomTile()
        {
            var empties = new List<int>(Size * Size);
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    if (Board[x, y] == 0) empties.Add(y * Size + x);
                }
            }
            if (empties.Count == 0) return;

            int pick = empties[rng.Next(empties.Count)];
            int px = pick % Size;
            int py = pick / Size;
            int tier = rng.Next(10) == 0 ? 2 : 1; // 10% chance for tier 2 (value 4)
            Board[px, py] = tier;
            PopTimer[px, py] = 0.85f;
            if (tier > BestTierInRun) BestTierInRun = tier;
        }

        public bool CanAnyMovePublic { get { return CanAnyMove(); } }

        public void ExportState(out int[] board16, out int score, out int bestTier, out int moves, out bool won)
        {
            board16 = new int[Size * Size];
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    board16[y * Size + x] = Board[x, y];
                }
            }
            score = Score;
            bestTier = BestTierInRun;
            moves = MoveCount;
            won = Won;
        }

        public bool RestoreState(int[] board16, int score, int bestTier, int moves, bool won)
        {
            if (board16 == null || board16.Length != Size * Size) return false;
            bool anyNonZero = false;
            for (int i = 0; i < board16.Length; i++)
            {
                if (board16[i] > 0) { anyNonZero = true; break; }
            }
            if (!anyNonZero) return false;

            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    int v = board16[y * Size + x];
                    Board[x, y] = v < 0 ? 0 : v;
                    PopTimer[x, y] = 0f;
                }
            }
            Score = score < 0 ? 0 : score;
            BestTierInRun = bestTier < 0 ? 0 : bestTier;
            MoveCount = moves < 0 ? 0 : moves;
            Won = won;
            JustWon = false;
            CanUndo = false;
            LastMergeGain = 0;
            GameOver = !CanAnyMove();
            return true;
        }

        private bool CanAnyMove()
        {
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    int v = Board[x, y];
                    if (v == 0) return true;
                    if (x + 1 < Size && Board[x + 1, y] == v) return true;
                    if (y + 1 < Size && Board[x, y + 1] == v) return true;
                }
            }
            return false;
        }
    }

    public enum MineDifficulty
    {
        Easy = 0,
        Medium = 1,
        Hard = 2
    }

    // Core Mine Sweeper engine with first-click safety zone, BFS flood reveal, and chord digging.
    public sealed class MineSweeperGame
    {
        private readonly Random rng = new Random();

        public MineDifficulty Difficulty { get; private set; }
        public int Cols { get; private set; }
        public int Rows { get; private set; }
        public int MineCount { get; private set; }
        public int FlagCount { get; private set; }
        public int RevealedCount { get; private set; }
        public bool Started { get; private set; }
        public bool Finished { get; private set; }
        public bool Victory { get; private set; }
        public float ElapsedSeconds { get; private set; }
        public int ExplodedX { get; private set; }
        public int ExplodedY { get; private set; }

        public bool[,] HasMine { get; private set; }
        public bool[,] Revealed { get; private set; }
        public bool[,] Flagged { get; private set; }
        public byte[,] Adjacent { get; private set; }

        public MineSweeperGame()
        {
            Reset(MineDifficulty.Easy);
        }

        public void Reset(MineDifficulty diff)
        {
            Difficulty = diff;
            switch (diff)
            {
                case MineDifficulty.Medium:
                    Cols = 14; Rows = 12; MineCount = 28; break;
                case MineDifficulty.Hard:
                    Cols = 18; Rows = 14; MineCount = 50; break;
                default:
                    Cols = 9; Rows = 9; MineCount = 10; break;
            }

            HasMine = new bool[Cols, Rows];
            Revealed = new bool[Cols, Rows];
            Flagged = new bool[Cols, Rows];
            Adjacent = new byte[Cols, Rows];
            FlagCount = 0;
            RevealedCount = 0;
            Started = false;
            Finished = false;
            Victory = false;
            ElapsedSeconds = 0f;
            ExplodedX = -1;
            ExplodedY = -1;
        }

        public void Tick(float dt)
        {
            if (Started && !Finished && dt > 0f)
            {
                ElapsedSeconds += dt;
            }
        }

        public bool Reveal(int x, int y)
        {
            if (Finished || x < 0 || y < 0 || x >= Cols || y >= Rows) return false;
            if (Flagged[x, y] || Revealed[x, y]) return false;

            if (!Started)
            {
                PlaceMinesSafe(x, y);
                Started = true;
            }

            if (HasMine[x, y])
            {
                ExplodedX = x;
                ExplodedY = y;
                Finished = true;
                Victory = false;
                for (int cy = 0; cy < Rows; cy++)
                {
                    for (int cx = 0; cx < Cols; cx++)
                    {
                        if (HasMine[cx, cy]) Revealed[cx, cy] = true;
                    }
                }
                return true;
            }

            FloodReveal(x, y);
            CheckVictory();
            return true;
        }

        public bool ToggleFlag(int x, int y)
        {
            if (Finished || x < 0 || y < 0 || x >= Cols || y >= Rows) return false;
            if (Revealed[x, y]) return false;

            Flagged[x, y] = !Flagged[x, y];
            FlagCount += Flagged[x, y] ? 1 : -1;
            return true;
        }

        public bool ChordReveal(int x, int y)
        {
            if (Finished || !Started || x < 0 || y < 0 || x >= Cols || y >= Rows) return false;
            if (!Revealed[x, y]) return false;
            int need = Adjacent[x, y];
            if (need <= 0) return false;

            int flags = 0;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx;
                    int ny = y + dy;
                    if (nx >= 0 && ny >= 0 && nx < Cols && ny < Rows && Flagged[nx, ny])
                    {
                        flags++;
                    }
                }
            }
            if (flags != need) return false;

            bool changed = false;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx;
                    int ny = y + dy;
                    if (nx >= 0 && ny >= 0 && nx < Cols && ny < Rows && !Flagged[nx, ny] && !Revealed[nx, ny])
                    {
                        if (Reveal(nx, ny)) changed = true;
                        if (Finished) return changed;
                    }
                }
            }
            return changed;
        }

        private void PlaceMinesSafe(int safeX, int safeY)
        {
            var pool = new List<int>(Cols * Rows);
            for (int y = 0; y < Rows; y++)
            {
                for (int x = 0; x < Cols; x++)
                {
                    int dx = x - safeX;
                    int dy = y - safeY;
                    if (dx >= -1 && dx <= 1 && dy >= -1 && dy <= 1) continue;
                    pool.Add(y * Cols + x);
                }
            }

            int placed = 0;
            while (placed < MineCount && pool.Count > 0)
            {
                int idx = rng.Next(pool.Count);
                int cell = pool[idx];
                pool.RemoveAt(idx);
                HasMine[cell % Cols, cell / Cols] = true;
                placed++;
            }

            for (int y = 0; y < Rows; y++)
            {
                for (int x = 0; x < Cols; x++)
                {
                    if (HasMine[x, y]) { Adjacent[x, y] = 0; continue; }
                    byte count = 0;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int nx = x + dx;
                            int ny = y + dy;
                            if (nx >= 0 && ny >= 0 && nx < Cols && ny < Rows && HasMine[nx, ny]) count++;
                        }
                    }
                    Adjacent[x, y] = count;
                }
            }
        }

        private void FloodReveal(int startX, int startY)
        {
            var queue = new Queue<int>(64);
            Revealed[startX, startY] = true;
            RevealedCount++;
            if (Adjacent[startX, startY] == 0) queue.Enqueue(startY * Cols + startX);

            while (queue.Count > 0)
            {
                int code = queue.Dequeue();
                int cx = code % Cols;
                int cy = code / Cols;
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = cx + dx;
                        int ny = cy + dy;
                        if (nx < 0 || ny < 0 || nx >= Cols || ny >= Rows) continue;
                        if (Revealed[nx, ny] || Flagged[nx, ny] || HasMine[nx, ny]) continue;
                        Revealed[nx, ny] = true;
                        RevealedCount++;
                        if (Adjacent[nx, ny] == 0) queue.Enqueue(ny * Cols + nx);
                    }
                }
            }
        }

        private void CheckVictory()
        {
            int target = Cols * Rows - MineCount;
            if (RevealedCount >= target)
            {
                Finished = true;
                Victory = true;
                FlagCount = MineCount;
                for (int y = 0; y < Rows; y++)
                {
                    for (int x = 0; x < Cols; x++)
                    {
                        if (HasMine[x, y]) Flagged[x, y] = true;
                    }
                }
            }
        }
    }

    // Compact 18x14 Slime Snake mini-game with queued direction changes and golden bonus gel.
    public sealed class SlimeSnakeGame
    {
        public const int Cols = 18;
        public const int Rows = 14;

        private readonly Random rng = new Random();
        private readonly List<int> body = new List<int>(64);
        private int dir = 3; // 0=Up, 1=Down, 2=Left, 3=Right
        private int queuedDir = 3;
        private float stepTimer;
        private int eatenCount;

        public IList<int> Body { get { return body; } }
        public int FoodCell { get; private set; }
        public bool FoodIsGolden { get; private set; }
        public int Score { get; private set; }
        public bool GameOver { get; private set; }
        public bool Paused { get; private set; }

        public SlimeSnakeGame()
        {
            Reset();
        }

        public void Reset()
        {
            body.Clear();
            int midY = Rows / 2;
            body.Add(midY * Cols + 6);
            body.Add(midY * Cols + 5);
            body.Add(midY * Cols + 4);
            dir = 3;
            queuedDir = 3;
            stepTimer = 0f;
            eatenCount = 0;
            Score = 0;
            GameOver = false;
            Paused = false;
            SpawnFood();
        }

        public void SetDirection(int nextDir)
        {
            if (nextDir < 0 || nextDir > 3 || GameOver) return;
            // Disallow instant 180-degree reversal into the neck.
            if ((dir == 0 && nextDir == 1) || (dir == 1 && nextDir == 0) ||
                (dir == 2 && nextDir == 3) || (dir == 3 && nextDir == 2))
            {
                return;
            }
            queuedDir = nextDir;
        }

        public void TogglePause()
        {
            if (!GameOver) Paused = !Paused;
        }

        // Returns true if score increased this step.
        public bool Tick(float dt)
        {
            if (GameOver || Paused || dt <= 0f) return false;
            float interval = Math.Max(0.085f, 0.21f - eatenCount * 0.004f);
            stepTimer += dt;
            if (stepTimer < interval) return false;
            stepTimer -= interval;

            dir = queuedDir;
            int head = body[0];
            int hx = head % Cols;
            int hy = head / Cols;
            if (dir == 0) hy--;
            else if (dir == 1) hy++;
            else if (dir == 2) hx--;
            else hx++;

            if (hx < 0 || hy < 0 || hx >= Cols || hy >= Rows)
            {
                GameOver = true;
                return false;
            }

            int nextCell = hy * Cols + hx;
            bool ate = nextCell == FoodCell;
            int checkLen = ate ? body.Count : body.Count - 1;
            for (int i = 0; i < checkLen; i++)
            {
                if (body[i] == nextCell)
                {
                    GameOver = true;
                    return false;
                }
            }

            body.Insert(0, nextCell);
            if (ate)
            {
                eatenCount++;
                Score += FoodIsGolden ? 20 : 10;
                SpawnFood();
                return true;
            }

            body.RemoveAt(body.Count - 1);
            return false;
        }

        private void SpawnFood()
        {
            var free = new List<int>(Cols * Rows);
            for (int cell = 0; cell < Cols * Rows; cell++)
            {
                bool occ = false;
                for (int i = 0; i < body.Count; i++)
                {
                    if (body[i] == cell) { occ = true; break; }
                }
                if (!occ) free.Add(cell);
            }
            if (free.Count == 0)
            {
                GameOver = true;
                return;
            }
            FoodCell = free[rng.Next(free.Count)];
            FoodIsGolden = eatenCount > 0 && ((eatenCount + 1) % 5 == 0);
        }
    }

    [DataContract]
    public sealed class ArcadeScoreRecord
    {
        [DataMember(Order = 0)]
        public int Best2048Score { get; set; }

        [DataMember(Order = 1)]
        public int Best2048Tier { get; set; }

        [DataMember(Order = 2)]
        public int ZenithCraftCount { get; set; }

        [DataMember(Order = 3)]
        public int MineBestEasySec { get; set; }

        [DataMember(Order = 4)]
        public int MineBestMediumSec { get; set; }

        [DataMember(Order = 5)]
        public int MineBestHardSec { get; set; }

        [DataMember(Order = 6)]
        public int MineWinCount { get; set; }

        [DataMember(Order = 7)]
        public int[] Saved2048Board { get; set; }

        [DataMember(Order = 8)]
        public int Saved2048Score { get; set; }

        [DataMember(Order = 9)]
        public int Saved2048BestTier { get; set; }

        [DataMember(Order = 10)]
        public int Saved2048Moves { get; set; }

        [DataMember(Order = 11)]
        public bool Saved2048Won { get; set; }

        [DataMember(Order = 12)]
        public int BestSnakeScore { get; set; }

        public int GetMineBest(MineDifficulty diff)
        {
            switch (diff)
            {
                case MineDifficulty.Medium: return MineBestMediumSec;
                case MineDifficulty.Hard: return MineBestHardSec;
                default: return MineBestEasySec;
            }
        }

        public bool TryRecordMineWin(MineDifficulty diff, int seconds)
        {
            if (seconds < 1) seconds = 1;
            MineWinCount++;
            bool newBest = false;
            switch (diff)
            {
                case MineDifficulty.Medium:
                    if (MineBestMediumSec == 0 || seconds < MineBestMediumSec) { MineBestMediumSec = seconds; newBest = true; }
                    break;
                case MineDifficulty.Hard:
                    if (MineBestHardSec == 0 || seconds < MineBestHardSec) { MineBestHardSec = seconds; newBest = true; }
                    break;
                default:
                    if (MineBestEasySec == 0 || seconds < MineBestEasySec) { MineBestEasySec = seconds; newBest = true; }
                    break;
            }
            return newBest;
        }
    }

    public static class ArcadeScoreStorage
    {
        public static ArcadeScoreRecord Load(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return new ArcadeScoreRecord();
                var serializer = new DataContractJsonSerializer(typeof(ArcadeScoreRecord));
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var rec = serializer.ReadObject(fs) as ArcadeScoreRecord;
                    return rec ?? new ArcadeScoreRecord();
                }
            }
            catch
            {
                return new ArcadeScoreRecord();
            }
        }

        public static void Save(string path, ArcadeScoreRecord record)
        {
            if (string.IsNullOrEmpty(path) || record == null) return;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string tmp = path + ".tmp";
                var serializer = new DataContractJsonSerializer(typeof(ArcadeScoreRecord));
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    serializer.WriteObject(fs, record);
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch
            {
            }
        }
    }
}
