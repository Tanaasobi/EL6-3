using System;
using System.Collections.Generic;

namespace Team3.Battle
{
    public sealed class Tank
    {
        public int Index;
        public BattlePlayer Player;

        // 能力値をティック単位に直したもの
        public Fix MaxHp, RamDamage, Speed, Defense, KnockbackResist;
        public Fix BulletDamage, BulletKnockback, BulletSpeed, BulletHp, BulletRadius, Radius;
        public Fix FireInterval;   // 何ティックに 1 発か
        public int BarrelTurn;     // 1 ティックで回る角度（時計回り）
        public int BulletLifeTicks;

        // 状態
        public FixVec2 Position;
        public FixVec2 PreviousPosition;
        public FixVec2 Direction;  // 長さ 1
        public FixVec2 Knockback;  // 1 ティックあたりの追加移動
        public int BarrelAngle;
        public int PreviousBarrelAngle;
        public Fix FireCooldown;
        public Fix Hp;
        public bool Alive;
        public int RespawnTick;

        // 成績
        public int Kills;
        public int Deaths;
        public Fix DamageDealt;
        public int DeathTick = -1;
    }

    public struct Bullet
    {
        public int Owner;
        public FixVec2 Position;
        public FixVec2 PreviousPosition;
        public FixVec2 Velocity;
        public Fix Damage;
        public Fix Hp;
        public Fix Radius;
        public Fix Knockback;
        public int TicksLeft;
        public bool Dead;
    }

    public enum BattleEventType : byte
    {
        Kill = 0,
        Respawn = 1,
        Shot = 2,
    }

    public struct BattleEvent
    {
        public int Tick;
        public BattleEventType Type;
        public int Killer;  // 戦車インデックス（-1 は範囲外など）
        public int Victim;
    }

    public struct BattleRanking
    {
        public int Rank;
        public int TankIndex;
        public int PlayerId;
        public string Name;
        public int Kills;
        public int Deaths;
        public int DamageDealt;
        public bool Survived;
    }

    /// <summary>
    /// 戦闘シミュレーション本体。入力は無く、BattleSetup だけで最後まで決まる。
    /// 全端末が同じ順序・同じ整数演算で進めるので、結果は完全に一致する。
    /// </summary>
    public sealed class BattleSimulation
    {
        private const int MinCellSize = 64;

        private readonly BattleSetup _setup;
        private readonly DeterministicRandom _rng;
        private readonly Tank[] _tanks;
        private readonly Bullet[] _bullets;
        private int _bulletCount;
        private readonly List<BattleEvent> _events = new List<BattleEvent>();

        // 弾の当たり判定用の格子
        private readonly int _gridSize;
        private readonly int _cellSize;
        private readonly int[] _cellHead;
        private readonly int[] _nextInCell;

        public BattleSimulation(BattleSetup setup)
        {
            _setup = setup ?? throw new ArgumentNullException(nameof(setup));
            _rng = new DeterministicRandom(setup.Seed);
            _bullets = new Bullet[setup.MaxBullets];
            _nextInCell = new int[setup.MaxBullets];
            // 隣り合うマスだけ調べれば済むよう、マスは一番大きい弾の直径より大きくする
            _cellSize = Math.Max(MinCellSize, (setup.MaxBulletRadius * 2).FloorToInt() + 2);
            _gridSize = Math.Max(1, (setup.ArenaHalfSize * 2).FloorToInt() / _cellSize + 2);
            _cellHead = new int[_gridSize * _gridSize];

            ZoneHalfSize = setup.ArenaHalfSize;
            _tanks = new Tank[setup.Players.Count];
            for (int i = 0; i < _tanks.Length; i++)
            {
                _tanks[i] = CreateTank(i, setup.Players[i]);
                Spawn(_tanks[i]);
            }
        }

        public BattleSetup Setup => _setup;
        public int Tick { get; private set; }
        public bool IsFinished { get; private set; }
        public Fix ZoneHalfSize { get; private set; }
        public Fix PreviousZoneHalfSize { get; private set; }
        public IReadOnlyList<Tank> Tanks => _tanks;
        public int BulletCount => _bulletCount;
        public IReadOnlyList<BattleEvent> Events => _events;

        public ref readonly Bullet GetBullet(int index) => ref _bullets[index];

        public int AliveCount
        {
            get
            {
                int n = 0;
                foreach (var t in _tanks) if (t.Alive) n++;
                return n;
            }
        }

        /// <summary>残り時間（ティック）。</summary>
        public int TicksRemaining => Math.Max(0, _setup.TimeLimitTick - Tick);

        // ================================================================ setup

        private Tank CreateTank(int index, BattlePlayer player)
        {
            var s = player.Stats;
            int rate = _setup.TickRate;
            var tank = new Tank
            {
                Index = index,
                Player = player,
                MaxHp = Fix.Max(Fix.One, s[StatType.MaxHp]),
                RamDamage = s[StatType.RamDamage],
                Speed = s[StatType.MoveSpeed] / rate,
                Defense = s[StatType.Defense],
                KnockbackResist = Fix.Clamp(s[StatType.KnockbackResist], Fix.Zero, Fix.One),
                BulletDamage = s[StatType.BulletDamage],
                BulletKnockback = s[StatType.BulletKnockback] / rate,
                BulletSpeed = Fix.Max(Fix.One, s[StatType.BulletSpeed] / rate),
                BulletHp = Fix.Max(Fix.One, s[StatType.BulletHp]),
                BulletRadius = BattleSetup.BulletRadiusOf(s),
                Radius = Fix.Max(Fix.FromInt(4), s[StatType.BodySize]),
            };

            Fix fireRate = s[StatType.FireRate];
            tank.FireInterval = fireRate.Raw > 0 ? Fix.FromInt(rate) / fireRate : Fix.FromInt(rate * 1000);
            // 度/秒 → 角度単位/ティック（時計回りなので負）
            tank.BarrelTurn = -(s[StatType.BarrelTurnSpeed] * Fix.FromInt(Fix.FullTurn / 360) / rate).FloorToInt();
            tank.BulletLifeTicks = Math.Max(1, (s[StatType.Range] / tank.BulletSpeed).FloorToInt());
            return tank;
        }

        private void Spawn(Tank t)
        {
            Fix limit = Fix.Max(Fix.Zero, ZoneHalfSize - t.Radius);
            FixVec2 pos = FixVec2.Zero;
            for (int attempt = 0; attempt < 20; attempt++)
            {
                pos = new FixVec2(_rng.Range(-limit, limit), _rng.Range(-limit, limit));
                if (!OverlapsAnyTank(t, pos)) break;
            }

            t.Position = pos;
            t.PreviousPosition = pos;
            t.Direction = FixVec2.FromAngle(_rng.Next(Fix.FullTurn));
            t.Knockback = FixVec2.Zero;
            t.BarrelAngle = _rng.Next(Fix.FullTurn);
            t.PreviousBarrelAngle = t.BarrelAngle;
            t.FireCooldown = t.FireInterval * _rng.NextFix(); // 一斉射撃にならないようずらす
            t.Hp = t.MaxHp;
            t.Alive = true;
        }

        private bool OverlapsAnyTank(Tank self, FixVec2 pos)
        {
            foreach (var o in _tanks)
            {
                if (o == null || o == self || !o.Alive) continue;
                Fix min = self.Radius + o.Radius + Fix.FromInt(40);
                if ((o.Position - pos).SqrMagnitude < min * min) return true;
            }
            return false;
        }

        // ================================================================ step

        /// <summary>1 ティック進める。</summary>
        public void Step()
        {
            if (IsFinished) return;
            Tick++;

            UpdateZone();
            foreach (var t in _tanks)
            {
                t.PreviousPosition = t.Position;
                t.PreviousBarrelAngle = t.BarrelAngle;
            }

            UpdateRespawns();
            UpdateTanks();
            UpdateBullets();
            ResolveBulletVsBullet();
            ResolveBulletVsTank();
            ResolveTankVsTank();
            CompactBullets();
            CheckFinished();
        }

        private void UpdateZone()
        {
            PreviousZoneHalfSize = ZoneHalfSize;
            if (_setup.Rule != BattleRule.BattleRoyale) return;

            int t = Tick - _setup.ShrinkStartTick;
            if (t <= 0) return;
            Fix progress = Fix.Min(Fix.One, Fix.Ratio(t, _setup.ShrinkTicks));
            Fix ratio = Fix.One - (Fix.One - _setup.MinZoneRatio) * progress;
            ZoneHalfSize = _setup.ArenaHalfSize * ratio;
        }

        private void UpdateRespawns()
        {
            if (_setup.Rule != BattleRule.Deathmatch) return;
            foreach (var t in _tanks)
            {
                if (t.Alive || t.RespawnTick <= 0 || Tick < t.RespawnTick) continue;
                Spawn(t);
                t.RespawnTick = 0;
                _events.Add(new BattleEvent { Tick = Tick, Type = BattleEventType.Respawn, Killer = -1, Victim = t.Index });
            }
        }

        private void UpdateTanks()
        {
            Fix resistFactor;
            foreach (var t in _tanks)
            {
                if (!t.Alive) continue;
                resistFactor = Fix.One - t.KnockbackResist;

                // 砲身を時計回りに回して射撃
                t.BarrelAngle = (t.BarrelAngle + t.BarrelTurn) & (Fix.FullTurn - 1);
                t.FireCooldown -= Fix.One;
                if (t.FireCooldown <= Fix.Zero)
                {
                    t.FireCooldown += t.FireInterval;
                    if (t.FireCooldown < Fix.Zero) t.FireCooldown = Fix.Zero;
                    Fire(t);
                    var barrel = FixVec2.FromAngle(t.BarrelAngle);
                    t.Knockback -= barrel * (_setup.FireRecoil * resistFactor);
                }

                // 直進 + ノックバック
                t.Position += t.Direction * t.Speed + t.Knockback;
                t.Knockback = t.Knockback * _setup.KnockbackRetain;
                BounceOffWalls(t);
            }
        }

        private void Fire(Tank t)
        {
            if (_bulletCount >= _bullets.Length) return;
            _events.Add(new BattleEvent { Tick = Tick, Type = BattleEventType.Shot, Killer = t.Index, Victim = -1 });
            var dir = FixVec2.FromAngle(t.BarrelAngle);
            var pos = t.Position + dir * (t.Radius + t.BulletRadius);
            _bullets[_bulletCount++] = new Bullet
            {
                Owner = t.Index,
                Position = pos,
                PreviousPosition = pos,
                Velocity = dir * t.BulletSpeed,
                Damage = t.BulletDamage,
                Hp = t.BulletHp,
                Radius = t.BulletRadius,
                Knockback = t.BulletKnockback,
                TicksLeft = t.BulletLifeTicks,
            };
        }

        private void BounceOffWalls(Tank t)
        {
            Fix limit = ZoneHalfSize - t.Radius;
            if (limit < Fix.Zero) limit = Fix.Zero;

            if (t.Position.X < -limit)
            {
                t.Position.X = -limit;
                if (t.Direction.X < Fix.Zero) t.Direction.X = -t.Direction.X;
                if (t.Knockback.X < Fix.Zero) t.Knockback.X = -t.Knockback.X;
            }
            else if (t.Position.X > limit)
            {
                t.Position.X = limit;
                if (t.Direction.X > Fix.Zero) t.Direction.X = -t.Direction.X;
                if (t.Knockback.X > Fix.Zero) t.Knockback.X = -t.Knockback.X;
            }

            if (t.Position.Y < -limit)
            {
                t.Position.Y = -limit;
                if (t.Direction.Y < Fix.Zero) t.Direction.Y = -t.Direction.Y;
                if (t.Knockback.Y < Fix.Zero) t.Knockback.Y = -t.Knockback.Y;
            }
            else if (t.Position.Y > limit)
            {
                t.Position.Y = limit;
                if (t.Direction.Y > Fix.Zero) t.Direction.Y = -t.Direction.Y;
                if (t.Knockback.Y > Fix.Zero) t.Knockback.Y = -t.Knockback.Y;
            }
        }

        private void UpdateBullets()
        {
            Fix z = ZoneHalfSize;
            for (int i = 0; i < _bulletCount; i++)
            {
                ref var b = ref _bullets[i];
                b.PreviousPosition = b.Position;
                b.Position += b.Velocity;
                b.TicksLeft--;
                if (b.TicksLeft <= 0 || Fix.Abs(b.Position.X) > z || Fix.Abs(b.Position.Y) > z) b.Dead = true;
            }
        }

        // ---------------------------------------------------------------- collisions

        private int CellCoord(Fix v)
        {
            int c = (v + _setup.ArenaHalfSize).FloorToInt() / _cellSize;
            return c < 0 ? 0 : c >= _gridSize ? _gridSize - 1 : c;
        }

        private void BuildBulletGrid()
        {
            Array.Fill(_cellHead, -1);
            // 逆順に入れると、各マスのリストがインデックス昇順になる
            for (int i = _bulletCount - 1; i >= 0; i--)
            {
                if (_bullets[i].Dead) continue;
                int cell = CellCoord(_bullets[i].Position.Y) * _gridSize + CellCoord(_bullets[i].Position.X);
                _nextInCell[i] = _cellHead[cell];
                _cellHead[cell] = i;
            }
        }

        /// <summary>弾同士: 体力を削り合い、低い方（同じなら両方）が消える。</summary>
        private void ResolveBulletVsBullet()
        {
            BuildBulletGrid();

            for (int i = 0; i < _bulletCount; i++)
            {
                if (_bullets[i].Dead) continue;
                int cx = CellCoord(_bullets[i].Position.X);
                int cy = CellCoord(_bullets[i].Position.Y);
                for (int y = cy - 1; y <= cy + 1; y++)
                {
                    if (y < 0 || y >= _gridSize) continue;
                    for (int x = cx - 1; x <= cx + 1; x++)
                    {
                        if (x < 0 || x >= _gridSize) continue;
                        for (int j = _cellHead[y * _gridSize + x]; j >= 0; j = _nextInCell[j])
                        {
                            if (j <= i || _bullets[j].Dead || _bullets[i].Dead) continue;
                            if (_bullets[j].Owner == _bullets[i].Owner) continue;
                            Fix reach = _bullets[i].Radius + _bullets[j].Radius;
                            if ((_bullets[j].Position - _bullets[i].Position).SqrMagnitude >= reach * reach) continue;

                            Fix m = Fix.Min(_bullets[i].Hp, _bullets[j].Hp);
                            _bullets[i].Hp -= m;
                            _bullets[j].Hp -= m;
                            if (_bullets[i].Hp <= Fix.Zero) _bullets[i].Dead = true;
                            if (_bullets[j].Hp <= Fix.Zero) _bullets[j].Dead = true;
                        }
                    }
                }
            }
        }

        /// <summary>弾と戦車: ダメージ = max(1, 弾の威力 - 防御力)。当たった弾は消える。</summary>
        private void ResolveBulletVsTank()
        {
            BuildBulletGrid();
            foreach (var t in _tanks)
            {
                if (!t.Alive) continue;
                Fix search = t.Radius + _setup.MaxBulletRadius;
                int x0 = CellCoord(t.Position.X - search), x1 = CellCoord(t.Position.X + search);
                int y0 = CellCoord(t.Position.Y - search), y1 = CellCoord(t.Position.Y + search);

                for (int y = y0; y <= y1 && t.Alive; y++)
                {
                    for (int x = x0; x <= x1 && t.Alive; x++)
                    {
                        for (int j = _cellHead[y * _gridSize + x]; j >= 0 && t.Alive; j = _nextInCell[j])
                        {
                            ref var b = ref _bullets[j];
                            if (b.Dead || b.Owner == t.Index) continue;
                            Fix reach = t.Radius + b.Radius;
                            if ((b.Position - t.Position).SqrMagnitude >= reach * reach) continue;

                            b.Dead = true;
                            var push = b.Velocity.Normalized(FixVec2.Zero) * (b.Knockback * (Fix.One - t.KnockbackResist));
                            t.Knockback += push;
                            ApplyDamage(t, Fix.Max(Fix.One, b.Damage - t.Defense), b.Owner);
                        }
                    }
                }
            }
        }

        /// <summary>戦車同士: お互いに体当たりダメージを与え、跳ね返る。</summary>
        private void ResolveTankVsTank()
        {
            var fallback = new FixVec2(Fix.One, Fix.Zero);
            for (int i = 0; i < _tanks.Length; i++)
            {
                var a = _tanks[i];
                if (!a.Alive) continue;
                for (int j = i + 1; j < _tanks.Length; j++)
                {
                    var b = _tanks[j];
                    if (!b.Alive || !a.Alive) continue;
                    Fix reach = a.Radius + b.Radius;
                    var d = b.Position - a.Position;
                    if (Fix.Abs(d.X) >= reach || Fix.Abs(d.Y) >= reach) continue;
                    Fix distSq = d.SqrMagnitude;
                    if (distSq >= reach * reach) continue;

                    Fix dist = Fix.Sqrt(distSq);
                    var n = dist.Raw > 0 ? new FixVec2(d.X / dist, d.Y / dist) : fallback;
                    var half = n * ((reach - dist) / 2);
                    a.Position -= half;
                    b.Position += half;

                    Fix da = FixVec2.Dot(a.Direction, n);
                    if (da > Fix.Zero) a.Direction = (a.Direction - n * (da * 2)).Normalized(a.Direction);
                    Fix db = FixVec2.Dot(b.Direction, n);
                    if (db < Fix.Zero) b.Direction = (b.Direction - n * (db * 2)).Normalized(b.Direction);

                    Fix damageToA = Fix.Max(Fix.One, b.RamDamage - a.Defense);
                    Fix damageToB = Fix.Max(Fix.One, a.RamDamage - b.Defense);
                    ApplyDamage(a, damageToA, b.Index);
                    ApplyDamage(b, damageToB, a.Index);
                }
            }
        }

        private void ApplyDamage(Tank victim, Fix amount, int attacker)
        {
            if (!victim.Alive) return; // すでに倒れている（同じティックの 2 発目など）
            Fix dealt = Fix.Min(amount, Fix.Max(Fix.Zero, victim.Hp));
            victim.Hp -= amount;
            if (attacker >= 0 && attacker != victim.Index) _tanks[attacker].DamageDealt += dealt;

            if (victim.Hp > Fix.Zero) return;

            victim.Hp = Fix.Zero;
            victim.Alive = false;
            victim.Deaths++;
            victim.DeathTick = Tick;
            if (attacker >= 0 && attacker != victim.Index) _tanks[attacker].Kills++;
            if (_setup.Rule == BattleRule.Deathmatch) victim.RespawnTick = Tick + Math.Max(1, _setup.RespawnTicks);
            _events.Add(new BattleEvent { Tick = Tick, Type = BattleEventType.Kill, Killer = attacker, Victim = victim.Index });
        }

        private void CompactBullets()
        {
            int w = 0;
            for (int r = 0; r < _bulletCount; r++)
            {
                if (_bullets[r].Dead) continue;
                if (w != r) _bullets[w] = _bullets[r];
                w++;
            }
            _bulletCount = w;
        }

        private void CheckFinished()
        {
            if (Tick >= _setup.TimeLimitTick) IsFinished = true;
            else if (_setup.Rule == BattleRule.BattleRoyale && AliveCount <= 1) IsFinished = true;
        }

        // ================================================================ results

        /// <summary>現在の順位。終了後に呼べば最終順位。</summary>
        public List<BattleRanking> GetRanking()
        {
            var order = new List<Tank>(_tanks);
            Comparison<Tank> compare;
            if (_setup.Rule == BattleRule.BattleRoyale)
            {
                // 生存者 → 後まで生き残った順 → 体力 → Kill 数
                compare = (a, b) =>
                {
                    int c = b.Alive.CompareTo(a.Alive);
                    if (c == 0 && !a.Alive) c = b.DeathTick.CompareTo(a.DeathTick);
                    if (c == 0 && a.Alive) c = b.Hp.CompareTo(a.Hp);
                    if (c == 0) c = b.Kills.CompareTo(a.Kills);
                    return c;
                };
            }
            else
            {
                // Kill 数 → 倒された回数が少ない → 与えたダメージ
                compare = (a, b) =>
                {
                    int c = b.Kills.CompareTo(a.Kills);
                    if (c == 0) c = a.Deaths.CompareTo(b.Deaths);
                    if (c == 0) c = b.DamageDealt.CompareTo(a.DamageDealt);
                    return c;
                };
            }
            // 同点のときはインデックス順（安定ソート代わり）
            order.Sort((a, b) =>
            {
                int c = compare(a, b);
                return c != 0 ? c : a.Index.CompareTo(b.Index);
            });

            var result = new List<BattleRanking>(order.Count);
            for (int i = 0; i < order.Count; i++)
            {
                var t = order[i];
                int rank = i > 0 && compare(order[i - 1], t) == 0 ? result[i - 1].Rank : i + 1;
                result.Add(new BattleRanking
                {
                    Rank = rank,
                    TankIndex = t.Index,
                    PlayerId = t.Player.PlayerId,
                    Name = t.Player.Name,
                    Kills = t.Kills,
                    Deaths = t.Deaths,
                    DamageDealt = t.DamageDealt.FloorToInt(),
                    Survived = t.Alive,
                });
            }
            return result;
        }

        /// <summary>状態のハッシュ。端末間でずれていないかの確認用。</summary>
        public ulong Checksum()
        {
            ulong h = 1469598103934665603UL;
            void Mix(long v)
            {
                h ^= unchecked((ulong)v);
                h *= 1099511628211UL;
            }

            Mix(Tick);
            foreach (var t in _tanks)
            {
                Mix(t.Position.X.Raw);
                Mix(t.Position.Y.Raw);
                Mix(t.Hp.Raw);
                Mix(t.BarrelAngle);
                Mix(t.Alive ? 1 : 0);
            }
            Mix(_bulletCount);
            for (int i = 0; i < _bulletCount; i++)
            {
                Mix(_bullets[i].Position.X.Raw);
                Mix(_bullets[i].Position.Y.Raw);
            }
            return h;
        }
    }
}
