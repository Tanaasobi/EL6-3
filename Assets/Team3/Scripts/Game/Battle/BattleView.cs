using System.Collections.Generic;
using Team3.Battle;
using Team3.Game.Network;
using Team3.Market;
using UnityEngine;

namespace Team3.Game.Battle
{
    /// <summary>
    /// 戦闘の描画。BattleSession のシミュレーションを読み、SpriteRenderer で表示する（状態は持たない）。
    /// プレイヤー端末: 自機を中心に追うカメラ。進行役 PC（自機なし）: フィールド全体を映すカメラ。
    /// シミュレーションは 30 回/秒なので、1 ティック前との間を補間して滑らかに見せる。
    /// </summary>
    public class BattleView : MonoBehaviour
    {
        // 見た目（明るいグリッドの床・丸い本体に砲身）
        private static readonly Color OutsideColor = new Color(0.72f, 0.72f, 0.72f);
        private static readonly Color FloorColor = new Color(0.80f, 0.81f, 0.82f);
        private static readonly Color GridLineColor = new Color(0.74f, 0.75f, 0.76f);
        private static readonly Color ZoneShadeColor = new Color(0.25f, 0.25f, 0.30f, 0.45f);
        private static readonly Color OwnColor = new Color(0.00f, 0.70f, 0.88f);
        private static readonly Color EnemyColor = new Color(0.94f, 0.33f, 0.36f);
        private static readonly Color BarrelColor = new Color(0.60f, 0.60f, 0.60f);
        private static readonly Color HpBackColor = new Color(0.25f, 0.25f, 0.25f, 0.9f);
        private static readonly Color HpFillColor = new Color(0.52f, 0.89f, 0.40f);

        /// <summary>プレイヤー端末で、短い辺に何単位ぶん映すか。</summary>
        private const float FollowViewSize = 1000f;

        private Camera _camera;
        private Transform _root;
        private SpriteRenderer _floor;
        private readonly SpriteRenderer[] _zoneShade = new SpriteRenderer[4];
        private readonly List<TankVisual> _tanks = new List<TankVisual>();
        private readonly List<SpriteRenderer> _bullets = new List<SpriteRenderer>();
        private BattleSimulation _bound;
        private Color[] _tankColors;

        private Sprite _circle;
        private Sprite _barrel;
        private Sprite _pixel;
        private Sprite _grid;

        private class TankVisual
        {
            public Transform Root;
            public SpriteRenderer Body;
            public Transform BarrelPivot;
            public SpriteRenderer Barrel;
            public Transform HpBack;
            public Transform HpFill;
            public TextMesh Name;
        }

        public static BattleView Create()
        {
            var go = new GameObject("BattleView");
            var view = go.AddComponent<BattleView>();
            view.Build();
            return view;
        }

        private void Build()
        {
            _circle = SpriteFactory.Circle(128, 0.12f);
            // 砲身: 長さ 1.9r・太さ 0.85r（縦横比 ≈ 2.24）
            _barrel = SpriteFactory.Box(134, 60, 7, new Vector2(0f, 0.5f));
            _pixel = SpriteFactory.Pixel();
            _grid = SpriteFactory.Grid(32, 50f, FloorColor, GridLineColor);

            _root = new GameObject("World").transform;
            _root.SetParent(transform, false);

            _floor = NewSprite("Floor", _grid, 0, _root);
            _floor.drawMode = SpriteDrawMode.Tiled;
            for (int i = 0; i < 4; i++)
            {
                _zoneShade[i] = NewSprite("ZoneShade" + i, _pixel, 1, _root);
                _zoneShade[i].color = ZoneShadeColor;
            }
            _root.gameObject.SetActive(false);
        }

        private SpriteRenderer NewSprite(string name, Sprite sprite, int order, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingOrder = order;
            return sr;
        }

        // ---------------------------------------------------------------- bind

        private void Bind(BattleSimulation sim, int localTank)
        {
            _bound = sim;
            foreach (var t in _tanks) Destroy(t.Root.gameObject);
            _tanks.Clear();

            float arena = sim.Setup.ArenaHalfSize.ToFloat() * 2f;
            _floor.size = new Vector2(arena, arena);
            _floor.transform.localPosition = Vector3.zero;

            _tankColors = new Color[sim.Tanks.Count];
            for (int i = 0; i < sim.Tanks.Count; i++)
            {
                _tankColors[i] = localTank >= 0
                    ? (i == localTank ? OwnColor : EnemyColor)
                    : Color.HSVToRGB((i * 0.618034f) % 1f, 0.62f, 0.92f); // 進行役画面は全員を色分け
                _tanks.Add(CreateTank(sim.Tanks[i], _tankColors[i], i == localTank));
            }
        }

        private TankVisual CreateTank(Tank tank, Color color, bool isLocal)
        {
            var v = new TankVisual { Root = new GameObject("Tank " + tank.Player.Name).transform };
            v.Root.SetParent(_root, false);
            float r = tank.Radius.ToFloat();

            v.BarrelPivot = new GameObject("BarrelPivot").transform;
            v.BarrelPivot.SetParent(v.Root, false);
            v.Barrel = NewSprite("Barrel", _barrel, 4, v.BarrelPivot);
            v.Barrel.color = BarrelColor;
            // 砲身の太さで口径（弾の大きさ）が分かるようにする。スプライトの高さは幅の 60/134
            float bulletDiameter = tank.BulletRadius.ToFloat() * 2f;
            float barrelWidth = Mathf.Clamp(bulletDiameter * 1.2f, r * 0.45f, r * 1.7f);
            v.Barrel.transform.localScale = new Vector3(r * 1.9f, barrelWidth / (60f / 134f), 1f);

            v.Body = NewSprite("Body", _circle, 5, v.Root);
            v.Body.color = color;
            v.Body.transform.localScale = new Vector3(r * 2f, r * 2f, 1f);

            float barWidth = Mathf.Max(30f, r * 2f);
            var back = NewSprite("HpBack", _pixel, 6, v.Root);
            back.color = HpBackColor;
            v.HpBack = back.transform;
            v.HpBack.localPosition = new Vector3(0, -r - 14f, 0);
            v.HpBack.localScale = new Vector3(barWidth + 4f, 9f, 1f);
            var fill = NewSprite("HpFill", _pixel, 7, v.Root);
            fill.color = HpFillColor;
            v.HpFill = fill.transform;
            v.HpFill.localScale = new Vector3(barWidth, 5f, 1f);

            var nameGo = new GameObject("Name");
            nameGo.transform.SetParent(v.Root, false);
            nameGo.transform.localPosition = new Vector3(0, r + 22f, 0);
            v.Name = nameGo.AddComponent<TextMesh>();
            v.Name.font = UI.UIFactory.Font;
            v.Name.GetComponent<MeshRenderer>().sharedMaterial = UI.UIFactory.Font.material;
            v.Name.GetComponent<MeshRenderer>().sortingOrder = 8;
            v.Name.text = tank.Player.Name;
            v.Name.fontSize = 48;
            v.Name.characterSize = isLocal ? 5.5f : 4.5f;
            v.Name.anchor = TextAnchor.MiddleCenter;
            v.Name.alignment = TextAlignment.Center;
            v.Name.color = new Color(0.2f, 0.2f, 0.22f);
            return v;
        }

        // ---------------------------------------------------------------- draw

        private void LateUpdate()
        {
            var session = BattleSession.Instance;
            var market = MarketSession.Instance;
            var sim = session != null ? session.Simulation : null;
            var phase = market != null && market.IsSpawned ? market.Phase.Value : GamePhase.Lobby;
            bool show = sim != null && (phase == GamePhase.Battle || phase == GamePhase.BattleResult);

            if (_root.gameObject.activeSelf != show) _root.gameObject.SetActive(show);
            if (!show) return;

            if (_camera == null) _camera = Camera.main;
            if (sim != _bound) Bind(sim, session.LocalTankIndex);

            // 表示は 1 ティック遅らせて、前のティックとの間を補間する
            float alpha = sim.IsFinished ? 1f : Mathf.Clamp01((float)(session.TargetTickExact - sim.Tick));

            DrawZone(sim, alpha);
            DrawTanks(sim, alpha);
            DrawBullets(sim, alpha);
            UpdateCamera(sim, session.LocalTankIndex, alpha);
        }

        private void DrawZone(BattleSimulation sim, float alpha)
        {
            float z = Mathf.Lerp(sim.PreviousZoneHalfSize.ToFloat(), sim.ZoneHalfSize.ToFloat(), alpha);
            if (z <= 0) z = sim.ZoneHalfSize.ToFloat();
            float far = sim.Setup.ArenaHalfSize.ToFloat() * 3f;
            // 範囲外（上下左右）を暗くする
            SetRect(_zoneShade[0], -far, z, far, far);
            SetRect(_zoneShade[1], -far, -far, far, -z);
            SetRect(_zoneShade[2], -far, -z, -z, z);
            SetRect(_zoneShade[3], z, -z, far, z);
        }

        private static void SetRect(SpriteRenderer sr, float xMin, float yMin, float xMax, float yMax)
        {
            float w = xMax - xMin, h = yMax - yMin;
            bool visible = w > 0.01f && h > 0.01f;
            if (sr.enabled != visible) sr.enabled = visible;
            if (!visible) return;
            sr.transform.localPosition = new Vector3((xMin + xMax) * 0.5f, (yMin + yMax) * 0.5f, 0);
            sr.transform.localScale = new Vector3(w, h, 1);
        }

        private void DrawTanks(BattleSimulation sim, float alpha)
        {
            for (int i = 0; i < _tanks.Count; i++)
            {
                var t = sim.Tanks[i];
                var v = _tanks[i];
                bool alive = t.Alive;
                if (v.Root.gameObject.activeSelf != alive) v.Root.gameObject.SetActive(alive);
                if (!alive) continue;

                // 復活直後など、大きく飛んだときは補間しない
                Vector2 prev = ToVector(t.PreviousPosition), cur = ToVector(t.Position);
                Vector2 pos = (cur - prev).sqrMagnitude > 200f * 200f ? cur : Vector2.Lerp(prev, cur, alpha);
                v.Root.localPosition = pos;

                int delta = ((t.BarrelAngle - t.PreviousBarrelAngle + Fix.FullTurn / 2) & (Fix.FullTurn - 1)) - Fix.FullTurn / 2;
                float angle = (t.PreviousBarrelAngle + delta * alpha) * (360f / Fix.FullTurn);
                v.BarrelPivot.localRotation = Quaternion.Euler(0, 0, angle);

                float ratio = t.MaxHp.Raw > 0 ? Mathf.Clamp01(t.Hp.ToFloat() / t.MaxHp.ToFloat()) : 0;
                float full = v.HpBack.localScale.x - 4f;
                v.HpFill.localScale = new Vector3(full * ratio, 5f, 1f);
                v.HpFill.localPosition = new Vector3(-full * (1 - ratio) * 0.5f, v.HpBack.localPosition.y, 0);
            }
        }

        private void DrawBullets(BattleSimulation sim, float alpha)
        {
            int count = sim.BulletCount;
            while (_bullets.Count < count) _bullets.Add(NewSprite("Bullet", _circle, 3, _root));

            for (int i = 0; i < _bullets.Count; i++)
            {
                var sr = _bullets[i];
                bool active = i < count;
                if (sr.gameObject.activeSelf != active) sr.gameObject.SetActive(active);
                if (!active) continue;

                ref readonly var b = ref sim.GetBullet(i);
                sr.transform.localPosition = Vector2.Lerp(ToVector(b.PreviousPosition), ToVector(b.Position), alpha);
                float size = b.Radius.ToFloat() * 2f;
                sr.transform.localScale = new Vector3(size, size, 1);
                sr.color = b.Owner >= 0 && b.Owner < _tankColors.Length ? _tankColors[b.Owner] : Color.gray;
            }
        }

        private void UpdateCamera(BattleSimulation sim, int localTank, float alpha)
        {
            if (_camera == null) return;
            _camera.orthographic = true;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = OutsideColor;

            float aspect = Mathf.Max(0.1f, _camera.aspect);
            Vector2 center;
            float halfHeight;

            bool follow = localTank >= 0 && localTank < _tanks.Count && sim.Tanks[localTank].Alive;
            if (follow)
            {
                center = _tanks[localTank].Root.localPosition;
                // 短い辺に FollowViewSize 単位ぶん映す
                halfHeight = aspect >= 1f ? FollowViewSize * 0.5f : FollowViewSize * 0.5f / aspect;
            }
            else
            {
                // フィールド全体（バトルロワイヤルでは縮んだ範囲）が収まるように
                float z = Mathf.Lerp(sim.PreviousZoneHalfSize.ToFloat(), sim.ZoneHalfSize.ToFloat(), alpha) * 1.08f;
                if (z <= 0) z = sim.Setup.ArenaHalfSize.ToFloat();
                center = Vector2.zero;
                halfHeight = aspect >= 1f ? z : z / aspect;
            }

            var target = new Vector3(center.x, center.y, -100f);
            var tr = _camera.transform;
            if (follow)
            {
                tr.position = target;
                _camera.orthographicSize = halfHeight;
            }
            else
            {
                float k = 1f - Mathf.Exp(-6f * Time.unscaledDeltaTime);
                tr.position = Vector3.Lerp(tr.position, target, k);
                _camera.orthographicSize = Mathf.Lerp(_camera.orthographicSize, halfHeight, k);
            }
            tr.rotation = Quaternion.identity;
            _camera.nearClipPlane = 0.1f;
            _camera.farClipPlane = 1000f;
        }

        private static Vector2 ToVector(FixVec2 v) => new Vector2(v.X.ToFloat(), v.Y.ToFloat());
    }
}
