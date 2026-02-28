using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Oxide.Core;
using Rust;
using UnityEngine;
using UnityEngine.AI;

namespace Oxide.Plugins
{
    [Info("BaseGuard", "Konstantin Gribov", "2.7.2")]
    [Description("Spawns Scientist NPCs to patrol a base with per-level permissions, patrol logic, anti-stuck and TC-friendly targeting.")]
    public class BaseGuard : RustPlugin
    {
        #region Config

        private class GuardLevel
        {
            [JsonProperty("Health")]
            public float Health = 100f;

            [JsonProperty("Weapon shortname")]
            public string Weapon = "rifle.semiauto";
        }

        private class GuardConfig
        {
            [JsonProperty("NPC prefab")]
            public string NpcPrefab = "assets/rust.ai/agents/npcplayer/humannpc/scientist/scientistnpc_roam.prefab";

            [JsonProperty("Optional clothing shortname")]
            public string NpcClothing = string.Empty;

            [JsonProperty("Spawn distance from player")]
            public float SpawnDistanceFromPlayer = 2f;

            [JsonProperty("TC detection radius")]
            public float TcDetectionRadius = 5f;

            [JsonProperty("Max guards per Tool Cupboard")]
            public int MaxGuardsPerCupboard = 3;

            [JsonProperty("Patrol radius around TC")]
            public float PatrolRadius = 12f;

            [JsonProperty("Fallback patrol radius around TC")]
            public float FallbackPatrolRadius = 30f;

            [JsonProperty("Patrol point search attempts per point")]
            public int PatrolPointSearchAttempts = 20;

            [JsonProperty("Patrol points count")]
            public int PatrolPoints = 5;

            [JsonProperty("Patrol tick interval (seconds)")]
            public float PatrolTickInterval = 0.25f;

            [JsonProperty("Distance to waypoint considered as arrived")]
            public float WaypointArrivalDistance = 1.8f;

            [JsonProperty("Walk phase min (seconds)")]
            public float WalkPhaseMinSeconds = 3f;

            [JsonProperty("Walk phase max (seconds)")]
            public float WalkPhaseMaxSeconds = 5f;

            [JsonProperty("Idle at waypoint min (seconds)")]
            public float IdleAtWaypointMinSeconds = 2f;

            [JsonProperty("Idle at waypoint max (seconds)")]
            public float IdleAtWaypointMaxSeconds = 5f;

            [JsonProperty("Obstacle check distance")]
            public float ObstacleCheckDistance = 1.6f;

            [JsonProperty("Avoidance step distance")]
            public float AvoidanceStepDistance = 3f;

            [JsonProperty("Max move time to one waypoint before switching (seconds)")]
            public float MaxMoveToWaypointSeconds = 20f;

            [JsonProperty("Enable anti-stuck teleport fallback")]
            public bool EnableAntiStuckTeleport = true;

            [JsonProperty("Stuck distance threshold")]
            public float StuckDistance = 0.25f;

            [JsonProperty("Consecutive stuck checks before teleport")]
            public int StuckChecksBeforeTeleport = 12;

            [JsonProperty("Consecutive low-move checks before waypoint skip")]
            public int StuckChecksBeforeWaypointSkip = 3;

            [JsonProperty("Forced recovery teleport after no-move ticks")]
            public int HardRecoveryTeleportTicks = 30;

            [JsonProperty("Safe teleport raycast height")]
            public float TeleportRaycastHeight = 50f;

            [JsonProperty("Combat detection radius")]
            public float CombatDetectionRadius = 35f;

            [JsonProperty("Assault distance to enemy")]
            public float AssaultDistance = 8f;

            [JsonProperty("Use cover movement in defense mode")]
            public bool UseCoverInDefenseMode = true;

            [JsonProperty("Cover seek distance")]
            public float CoverSeekDistance = 6f;

            [JsonProperty("Combat repath interval (seconds)")]
            public float CombatRepathInterval = 0.35f;

            [JsonProperty("Tactical decision interval (seconds)")]
            public float TacticalDecisionInterval = 0.6f;

            [JsonProperty("Target memory duration (seconds)")]
            public float TargetMemorySeconds = 6f;

            [JsonProperty("Preferred combat distance")]
            public float PreferredCombatDistance = 12f;

            [JsonProperty("Flank distance")]
            public float FlankDistance = 7f;

            [JsonProperty("Retreat when health percentage below")]
            public float RetreatHealthPercent = 0.3f;

            [JsonProperty("Line of sight raycast height")]
            public float LineOfSightHeight = 1.55f;

            [JsonProperty("Enable squad roles")]
            public bool EnableSquadRoles = true;

            [JsonProperty("Enable threat table")]
            public bool EnableThreatTable = true;

            [JsonProperty("Enable tactical node cache")]
            public bool EnableTacticalNodeCache = true;

            [JsonProperty("Tactical nodes around TC")]
            public int TacticalNodeCount = 12;

            [JsonProperty("Enable focus fire sharing")]
            public bool EnableFocusFire = true;

            [JsonProperty("Focus fire memory (seconds)")]
            public float FocusFireMemorySeconds = 4f;

            [JsonProperty("Enable soft leash to TC")]
            public bool EnableSoftLeash = true;

            [JsonProperty("Leash multiplier of patrol radius")]
            public float LeashRadiusMultiplier = 1.8f;

            [JsonProperty("Enable investigate sound reactions")]
            public bool EnableSoundInvestigation = true;

            [JsonProperty("Investigation memory (seconds)")]
            public float InvestigationMemorySeconds = 5f;

            [JsonProperty("Avoid friendly fire lane")]
            public bool AvoidFriendlyFireLine = true;

            [JsonProperty("Friendly fire lane width")]
            public float FriendlyFireLaneWidth = 1.25f;

            [JsonProperty("Enable debug mode")]
            public bool DebugMode;

            [JsonProperty("Debug to server console")]
            public bool DebugToServerConsole = true;

            [JsonProperty("Debug to online admins")]
            public bool DebugToOnlineAdmins;

            [JsonProperty("Debug interval seconds")]
            public float DebugIntervalSeconds = 2f;

            [JsonProperty("Guard levels")]
            public Dictionary<int, GuardLevel> Levels = new Dictionary<int, GuardLevel>
            {
                [1] = new GuardLevel { Health = 100f, Weapon = "rifle.semiauto" },
                [2] = new GuardLevel { Health = 200f, Weapon = "rifle.ak" },
                [3] = new GuardLevel { Health = 300f, Weapon = "rifle.lr300" }
            };
        }

        private GuardConfig _config;

        protected override void LoadDefaultConfig() => _config = new GuardConfig();

        protected override void LoadConfig()
        {
            base.LoadConfig();

            try
            {
                _config = Config.ReadObject<GuardConfig>() ?? new GuardConfig();
            }
            catch (Newtonsoft.Json.JsonReaderException ex)
            {
                PrintWarning($"Config parse failed, loading defaults and rewriting config: {ex.Message}");
                LoadDefaultConfig();
                SaveConfig();
            }
            catch (Exception ex)
            {
                PrintWarning($"Config load failed, loading defaults and rewriting config: {ex.Message}");
                LoadDefaultConfig();
                SaveConfig();
            }

            EnsureConfigDefaults();
            SaveConfig();
        }

        protected override void SaveConfig() => Config.WriteObject(_config, true);

        #endregion

        #region Data

        private class GuardData
        {
            [JsonProperty("Player -> TC -> NPC ids")]
            public Dictionary<ulong, Dictionary<ulong, List<ulong>>> PlayerGuards = new Dictionary<ulong, Dictionary<ulong, List<ulong>>>();
        }

        private GuardData _data;

        private readonly Dictionary<ulong, HashSet<ulong>> _npcFriendlies = new Dictionary<ulong, HashSet<ulong>>();
        private readonly Dictionary<ulong, List<Timer>> _npcTimers = new Dictionary<ulong, List<Timer>>();
        private readonly Dictionary<ulong, GuardBrainState> _npcBrains = new Dictionary<ulong, GuardBrainState>();
        private readonly Dictionary<ulong, TcTacticalContext> _tcTactical = new Dictionary<ulong, TcTacticalContext>();
        private readonly Dictionary<ulong, float> _investigationMemory = new Dictionary<ulong, float>();

        private enum GuardRole
        {
            Assault,
            Flanker,
            Support
        }

        private class GuardThreat
        {
            public float score;
            public float lastSeen;
        }

        private class TcTacticalContext
        {
            public readonly List<Vector3> tacticalNodes = new List<Vector3>();
            public readonly Dictionary<ulong, GuardRole> roles = new Dictionary<ulong, GuardRole>();
            public readonly Dictionary<ulong, ulong> focusTargets = new Dictionary<ulong, ulong>();
            public readonly Dictionary<ulong, float> focusTimes = new Dictionary<ulong, float>();
        }

        private class GuardBrainState
        {
            public List<Vector3> patrolPoints;
            public ulong tcId;
            public Vector3 tcPos;
            public GuardRole role;
            public int currentIndex;
            public Vector3 currentTarget;
            public Vector3 lastPosition;
            public int waypointStuckChecks;
            public int teleportStuckChecks;
            public int hardRecoveryTicks;
            public float idleTimeLeft;
            public float walkTimeLeft;
            public bool isIdling = true;
            public float targetMoveTime;
            public float nextTacticalThinkTime;
            public BasePlayer lastTarget;
            public float lastTargetSeenTime;
            public readonly Dictionary<ulong, GuardThreat> threats = new Dictionary<ulong, GuardThreat>();
            public float nextDebugTime;
        }

        private void SaveData()
        {
            if (_data != null)
                Interface.Oxide.DataFileSystem.WriteObject(Name, _data);
        }

        #endregion

        #region Hooks

        private void Init()
        {
            try
            {
                _data = Interface.Oxide.DataFileSystem.ReadObject<GuardData>(Name) ?? new GuardData();
            }
            catch
            {
                _data = new GuardData();
            }

            PruneStaleGuardData();

            foreach (var level in _config.Levels.Keys)
            {
                permission.RegisterPermission(GetPermission(level), this);
            }
        }

        private void Unload()
        {
            var changed = false;

            foreach (var npcId in _npcFriendlies.Keys.ToList())
            {
                var entity = BaseNetworkable.serverEntities.Find(new NetworkableId(npcId)) as BaseCombatEntity;
                if (entity != null && !entity.IsDestroyed)
                    entity.Kill();

                changed |= RemoveNpcFromData(npcId);
            }

            foreach (var kvp in _npcTimers)
                foreach (var t in kvp.Value)
                    t?.Destroy();

            _npcTimers.Clear();
            _npcFriendlies.Clear();
            _npcBrains.Clear();
            _tcTactical.Clear();
            _investigationMemory.Clear();

            if (changed)
                SaveData();
        }

        // Friendly-fire/targeting compatibility hook for NPC logic.
        private object CanNpcTarget(BaseNpc npc, BaseEntity target)
        {
            if (npc?.net == null || target == null)
                return null;

            if (!(target is BasePlayer player) || player.userID == 0)
                return null;

            var npcId = npc.net.ID.Value;
            if (_npcFriendlies.TryGetValue(npcId, out var friendlies) && friendlies.Contains(player.userID))
                return false;

            return null;
        }

        private object CanNpcTarget(NPCPlayer npc, BaseEntity target)
        {
            if (npc?.net == null || !(target is BasePlayer player) || player.userID == 0)
                return null;

            return IsFriendlyTarget(npc.net.ID.Value, player.userID) ? (object)false : null;
        }

        private object CanNpcPlayerTarget(BaseNpc npc, BasePlayer target)
        {
            if (npc?.net == null || target == null)
                return null;

            if (IsFriendlyTarget(npc.net.ID.Value, target.userID))
                return false;

            return null;
        }

        private object CanNpcPlayerTarget(NPCPlayer npc, BasePlayer target)
        {
            if (npc?.net == null || target == null)
                return null;

            return IsFriendlyTarget(npc.net.ID.Value, target.userID) ? (object)false : null;
        }

        private object OnNpcTarget(BaseNpc npc, BaseEntity target)
        {
            if (npc?.net == null || !(target is BasePlayer player))
                return null;

            if (IsFriendlyTarget(npc.net.ID.Value, player.userID))
                return false;

            return null;
        }

        private object OnNpcTarget(NPCPlayer npc, BaseEntity target)
        {
            if (npc?.net == null || !(target is BasePlayer player))
                return null;

            return IsFriendlyTarget(npc.net.ID.Value, player.userID) ? (object)false : null;
        }

        private object OnNpcPlayerTarget(BaseNpc npc, BasePlayer target)
        {
            if (npc?.net == null || target == null)
                return null;

            if (IsFriendlyTarget(npc.net.ID.Value, target.userID))
                return false;

            return null;
        }

        private object OnNpcPlayerTarget(NPCPlayer npc, BasePlayer target)
        {
            if (npc?.net == null || target == null)
                return null;

            if (IsFriendlyTarget(npc.net.ID.Value, target.userID))
                return false;

            return null;
        }

        private void OnNpcTargetSet(NPCPlayer npc, BaseEntity target)
        {
            if (npc?.net == null || !(target is BasePlayer player))
                return;

            if (!IsFriendlyTarget(npc.net.ID.Value, player.userID))
                return;

            var jitter = UnityEngine.Random.insideUnitSphere;
            jitter.y = 0f;
            npc.SetDestination(npc.transform.position + jitter.normalized * 2f);
            DebugNpc(npc.net.ID.Value, $"Friendly target intercepted for {player.userID}");
        }


        private bool IsFriendlyTarget(ulong npcId, ulong playerId)
        {
            return _npcFriendlies.TryGetValue(npcId, out var friendlies) && friendlies.Contains(playerId);
        }


        private object OnEntityTakeDamage(BaseCombatEntity entity, HitInfo info)
        {
            if (entity == null || info == null)
                return null;

            if (!(entity is BasePlayer victim) || victim.userID == 0)
                return null;

            var attackerNpcId = GetAttackerNpcId(info);
            if (attackerNpcId == 0)
                return null;

            if (!IsFriendlyTarget(attackerNpcId, victim.userID))
                return null;

            info.damageTypes.Clear();
            info.DoHitEffects = false;
            info.HitMaterial = 0;
            DebugNpc(attackerNpcId, $"Blocked friendly damage to {victim.userID}");
            return true;
        }

        private void OnPlayerAttack(BasePlayer attacker, HitInfo info)
        {
            if (!_config.EnableSoundInvestigation || info == null)
                return;

            var hitPos = info.HitPositionWorld;
            if (hitPos == Vector3.zero)
                hitPos = info.PointStart;
            if (hitPos == Vector3.zero && attacker != null)
                hitPos = attacker.transform.position;

            if (hitPos == Vector3.zero)
                return;

            foreach (var (npcId, brain) in _npcBrains)
            {
                if ((brain.tcPos - hitPos).sqrMagnitude <= (_config.CombatDetectionRadius * _config.CombatDetectionRadius * 1.6f))
                {
                    _investigationMemory[npcId] = Time.time + _config.InvestigationMemorySeconds;
                }
            }
        }

        private ulong GetAttackerNpcId(HitInfo info)
        {
            var attackerEntity = info.Initiator as BaseEntity;
            if (attackerEntity?.net != null && _npcFriendlies.ContainsKey(attackerEntity.net.ID.Value))
                return attackerEntity.net.ID.Value;

            var attackerPlayer = info.InitiatorPlayer;
            if (attackerPlayer?.net != null && _npcFriendlies.ContainsKey(attackerPlayer.net.ID.Value))
                return attackerPlayer.net.ID.Value;

            if (attackerEntity is HeldEntity held)
            {
                var owner = held.GetOwnerPlayer();
                if (owner?.net != null && _npcFriendlies.ContainsKey(owner.net.ID.Value))
                    return owner.net.ID.Value;
            }

            if (info.Weapon?.GetOwnerPlayer()?.net != null)
            {
                var weaponOwnerId = info.Weapon.GetOwnerPlayer().net.ID.Value;
                if (_npcFriendlies.ContainsKey(weaponOwnerId))
                    return weaponOwnerId;
            }

            return 0;
        }

        private void OnEntityKill(BaseNetworkable entity)
        {
            if (entity?.net == null)
                return;

            if (entity is BuildingPrivlidge)
            {
                _tcTactical.Remove(entity.net.ID.Value);
                RemoveGuardsForCupboard(entity.net.ID.Value);
                return;
            }

            var npcId = entity.net.ID.Value;
            if (!_npcTimers.ContainsKey(npcId) && !_npcFriendlies.ContainsKey(npcId))
                return;

            if (_npcTimers.TryGetValue(npcId, out var timers))
            {
                foreach (var t in timers)
                    t?.Destroy();

                _npcTimers.Remove(npcId);
            }

            _npcFriendlies.Remove(npcId);
            _npcBrains.Remove(npcId);
            _investigationMemory.Remove(npcId);
            foreach (var ctx in _tcTactical.Values)
            {
                ctx.roles.Remove(npcId);
                ctx.focusTargets.Remove(npcId);
                ctx.focusTimes.Remove(npcId);
            }

            if (RemoveNpcFromData(npcId))
                SaveData();
        }

        private bool RemoveNpcFromData(ulong npcId)
        {
            var changed = false;

            foreach (var playerEntry in _data.PlayerGuards.ToList())
            {
                foreach (var tcEntry in playerEntry.Value.ToList())
                {
                    if (tcEntry.Value.Remove(npcId))
                        changed = true;

                    if (tcEntry.Value.Count == 0)
                    {
                        playerEntry.Value.Remove(tcEntry.Key);
                        changed = true;
                    }
                }

                if (playerEntry.Value.Count == 0)
                {
                    _data.PlayerGuards.Remove(playerEntry.Key);
                    changed = true;
                }
            }

            return changed;
        }

        private int GetGuardCountForCupboard(ulong tcId)
        {
            var count = 0;
            foreach (var playerEntry in _data.PlayerGuards.Values)
            {
                if (playerEntry.TryGetValue(tcId, out var npcIds))
                    count += npcIds.Count;
            }
            return count;
        }

        private void RemoveGuardsForCupboard(ulong tcId)
        {
            var changed = false;

            foreach (var playerEntry in _data.PlayerGuards.ToList())
            {
                if (!playerEntry.Value.TryGetValue(tcId, out var npcIds))
                    continue;

                foreach (var npcId in npcIds.ToList())
                {
                    var entity = BaseNetworkable.serverEntities.Find(new NetworkableId(npcId)) as BaseCombatEntity;
                    if (entity != null && !entity.IsDestroyed)
                        entity.Kill();

                    changed |= RemoveNpcFromData(npcId);
                }

                if (playerEntry.Value.ContainsKey(tcId))
                {
                    playerEntry.Value.Remove(tcId);
                    changed = true;
                }

                if (playerEntry.Value.Count == 0)
                {
                    _data.PlayerGuards.Remove(playerEntry.Key);
                    changed = true;
                }
            }

            if (changed)
                SaveData();
        }

        #endregion

        #region Commands

        [ChatCommand("addguard")]
        private void CmdAddGuard(BasePlayer player, string command, string[] args)
        {
            if (player == null || !player.IsConnected)
                return;

            if (args.Length >= 1 && args[0].Equals("debug", StringComparison.OrdinalIgnoreCase))
            {
                if (!player.IsAdmin)
                {
                    ReplyToPlayer(player, "Debug mode can only be changed by admins.");
                    return;
                }

                if (args.Length < 2 || !(args[1].Equals("on", StringComparison.OrdinalIgnoreCase) || args[1].Equals("off", StringComparison.OrdinalIgnoreCase)))
                {
                    ReplyToPlayer(player, "Usage: /addguard debug on|off");
                    return;
                }

                _config.DebugMode = args[1].Equals("on", StringComparison.OrdinalIgnoreCase);
                SaveConfig();
                ReplyToPlayer(player, $"Debug mode: {(_config.DebugMode ? "ON" : "OFF")}");
                return;
            }

            if (args.Length == 0)
            {
                ReplyToPlayer(player, $"Usage: /addguard {GetLevelUsage()}|remove|debug on|off");
                return;
            }

            var tc = GetNearbyTc(player);
            if (tc == null)
            {
                ReplyToPlayer(player, "You must be near an authorized Tool Cupboard.");
                return;
            }

            var arg = args[0].ToLowerInvariant();
            if (arg == "remove")
            {
                RemoveGuards(player, tc);
                return;
            }

            if (!int.TryParse(arg, out var level) || !_config.Levels.ContainsKey(level))
            {
                ReplyToPlayer(player, $"Invalid level. Available: {string.Join(", ", _config.Levels.Keys.OrderBy(x => x))}");
                return;
            }

            if (!HasLevelPermission(player, level))
            {
                ReplyToPlayer(player, $"You do not have permission for level {level} guards.");
                return;
            }

            var maxGuards = Math.Max(1, _config.MaxGuardsPerCupboard);
            if (GetGuardCountForCupboard(tc.net.ID.Value) >= maxGuards)
            {
                ReplyToPlayer(player, $"This cupboard already has the maximum number of guards ({maxGuards}).");
                return;
            }

            SpawnGuard(player, tc, level);
        }

        #endregion

        #region Guard logic

        private static string GetPermission(int level) => $"baseguard.use{level}";

        private static string GetLegacyPermission(int level) => $"addguard.use{level}";

        private bool HasLevelPermission(BasePlayer player, int level)
        {
            var userId = player.UserIDString;
            return permission.UserHasPermission(userId, GetPermission(level))
                   || permission.UserHasPermission(userId, GetLegacyPermission(level));
        }

        private static void ReplyToPlayer(BasePlayer player, string message) => player.ChatMessage($"<color=#8fc9ff>[BaseGuard]</color> {message}");

        private void DebugNpc(ulong npcId, string message)
        {
            if (!_config.DebugMode)
                return;

            var line = $"[BaseGuard:DEBUG][NPC {npcId}] {message}";

            if (_config.DebugToServerConsole)
                Puts(line);

            if (_config.DebugToOnlineAdmins)
            {
                foreach (var p in BasePlayer.activePlayerList)
                {
                    if (p != null && p.IsConnected && p.IsAdmin)
                        p.ChatMessage($"<color=#f7d45a>{line}</color>");
                }
            }
        }

        private void DebugNpc(GuardBrainState brain, ulong npcId, string message)
        {
            if (!_config.DebugMode)
                return;

            var now = Time.time;
            if (brain != null)
            {
                if (now < brain.nextDebugTime)
                    return;
                brain.nextDebugTime = now + Mathf.Max(0.25f, _config.DebugIntervalSeconds);
            }

            DebugNpc(npcId, message);
        }

        private string GetLevelUsage()
        {
            var levels = _config.Levels.Keys.OrderBy(x => x).ToList();
            return levels.Count > 0 ? string.Join("|", levels) : "<level>";
        }

        private void EnsureConfigDefaults()
        {
            _config.Levels ??= new Dictionary<int, GuardLevel>();
            _config.MaxGuardsPerCupboard = Math.Max(1, _config.MaxGuardsPerCupboard);
            _config.TargetMemorySeconds = Math.Max(0f, _config.TargetMemorySeconds);
            _config.TacticalDecisionInterval = Math.Max(0.1f, _config.TacticalDecisionInterval);
            _config.PreferredCombatDistance = Math.Max(2f, _config.PreferredCombatDistance);
            _config.FlankDistance = Math.Max(1.5f, _config.FlankDistance);
            _config.RetreatHealthPercent = Mathf.Clamp01(_config.RetreatHealthPercent);
            _config.LineOfSightHeight = Mathf.Clamp(_config.LineOfSightHeight, 0.8f, 2.2f);
            _config.TacticalNodeCount = Mathf.Clamp(_config.TacticalNodeCount, 4, 48);
            _config.FocusFireMemorySeconds = Math.Max(0.5f, _config.FocusFireMemorySeconds);
            _config.LeashRadiusMultiplier = Mathf.Clamp(_config.LeashRadiusMultiplier, 1f, 5f);
            _config.InvestigationMemorySeconds = Math.Max(0f, _config.InvestigationMemorySeconds);
            _config.FriendlyFireLaneWidth = Mathf.Clamp(_config.FriendlyFireLaneWidth, 0.25f, 4f);
            _config.DebugIntervalSeconds = Mathf.Clamp(_config.DebugIntervalSeconds, 0.25f, 30f);
            _config.StuckChecksBeforeTeleport = Math.Max(1, _config.StuckChecksBeforeTeleport);
            _config.StuckChecksBeforeWaypointSkip = Math.Max(1, _config.StuckChecksBeforeWaypointSkip);
            _config.HardRecoveryTeleportTicks = Math.Max(12, _config.HardRecoveryTeleportTicks);

            foreach (var key in _config.Levels.Keys.ToList())
            {
                if (key <= 0 || _config.Levels[key] == null)
                {
                    _config.Levels.Remove(key);
                    continue;
                }

                _config.Levels[key].Health = Math.Max(1f, _config.Levels[key].Health);
                if (string.IsNullOrWhiteSpace(_config.Levels[key].Weapon))
                    _config.Levels[key].Weapon = "rifle.semiauto";
            }

            if (_config.Levels.Count == 0)
            {
                _config.Levels[1] = new GuardLevel { Health = 100f, Weapon = "rifle.semiauto" };
                _config.Levels[2] = new GuardLevel { Health = 200f, Weapon = "rifle.ak" };
                _config.Levels[3] = new GuardLevel { Health = 300f, Weapon = "rifle.lr300" };
            }
        }

        private void PruneStaleGuardData()
        {
            var hadChanges = false;

            foreach (var playerEntry in _data.PlayerGuards.ToList())
            {
                foreach (var tcEntry in playerEntry.Value.ToList())
                {
                    tcEntry.Value.RemoveAll(npcId => BaseNetworkable.serverEntities.Find(new NetworkableId(npcId)) == null);

                    if (tcEntry.Value.Count == 0)
                    {
                        playerEntry.Value.Remove(tcEntry.Key);
                        hadChanges = true;
                    }
                }

                if (playerEntry.Value.Count == 0)
                {
                    _data.PlayerGuards.Remove(playerEntry.Key);
                    hadChanges = true;
                }
            }

            if (hadChanges)
                SaveData();
        }

        private BuildingPrivlidge GetNearbyTc(BasePlayer player)
        {
            var colliders = Physics.OverlapSphere(player.transform.position, _config.TcDetectionRadius);
            foreach (var col in colliders)
            {
                var tc = col.GetComponentInParent<BuildingPrivlidge>();
                if (tc == null)
                    continue;

                if (tc.IsAuthed(player))
                    return tc;
            }

            return null;
        }


        private static ulong ExtractUserId(object authEntry)
        {
            if (authEntry == null)
                return 0;

            if (authEntry is ulong u)
                return u;

            var t = authEntry.GetType();
            var prop = t.GetProperty("userid") ?? t.GetProperty("userID");
            if (prop != null)
            {
                var v = prop.GetValue(authEntry, null);
                if (v is ulong pu)
                    return pu;
                if (v is long pl && pl > 0)
                    return (ulong)pl;
                if (v is uint pui)
                    return pui;
                if (v is int pi && pi > 0)
                    return (ulong)pi;
            }

            var field = t.GetField("userid") ?? t.GetField("userID");
            if (field != null)
            {
                var v = field.GetValue(authEntry);
                if (v is ulong fu)
                    return fu;
                if (v is long fl && fl > 0)
                    return (ulong)fl;
                if (v is uint fui)
                    return fui;
                if (v is int fi && fi > 0)
                    return (ulong)fi;
            }

            return 0;
        }

        private void SpawnGuard(BasePlayer owner, BuildingPrivlidge tc, int level)
        {
            var spawnPos = owner.transform.position + UnityEngine.Random.insideUnitSphere * _config.SpawnDistanceFromPlayer;
            spawnPos.y = owner.transform.position.y;

            if (!TryFindValidSpawnPosition(owner.transform.position, tc.transform.position, out spawnPos))
            {
                ReplyToPlayer(owner, "Unable to find a valid NavMesh spawn position for this guard at your base.");
                return;
            }

            var entity = GameManager.server.CreateEntity(_config.NpcPrefab, spawnPos, Quaternion.identity, true);
            var npc = entity as NPCPlayer;
            if (npc == null)
            {
                entity?.Kill();
                ReplyToPlayer(owner, "Failed to spawn NPC from configured prefab.");
                return;
            }

            var lvl = _config.Levels[level];

            npc.enableSaving = false;
            npc.Spawn();
            npc.InitializeHealth(lvl.Health, lvl.Health);

            SetupNpcGear(npc, lvl.Weapon);

            var friendlyPlayers = new HashSet<ulong> { owner.userID };
            if (tc.OwnerID.IsSteamId())
                friendlyPlayers.Add(tc.OwnerID);

            foreach (var authed in tc.authorizedPlayers)
            {
                var authedId = ExtractUserId(authed);
                if (authedId.IsSteamId())
                    friendlyPlayers.Add(authedId);
            }

            var tcId = tc.net.ID.Value;
            _npcFriendlies[npc.net.ID.Value] = friendlyPlayers;
            DebugNpc(npc.net.ID.Value, $"Spawned near TC {tcId}. Friendlies: {string.Join(",", friendlyPlayers.Take(12))}");

            var patrolPoints = GeneratePatrolPoints(tc);
            if (patrolPoints.Count < 2)
            {
                // If TC area has poor nav coverage, fallback around actual spawned npc position.
                ExtendPatrolPointsFromPosition(spawnPos, patrolPoints, 8f, 18f, 8);
            }

            if (patrolPoints.Count < 2)
            {
                npc.Kill();
                ReplyToPlayer(owner, "Guard spawn aborted: no valid patrol NavMesh points found near this cupboard.");
                return;
            }

            var tcPos = tc.transform.position;
            var role = ResolveRoleForNpc(tcId, npc.net.ID.Value);

            var startIndex = UnityEngine.Random.Range(0, patrolPoints.Count);
            var brain = new GuardBrainState
            {
                patrolPoints = patrolPoints,
                tcId = tcId,
                tcPos = tcPos,
                role = role,
                currentIndex = startIndex,
                currentTarget = patrolPoints[startIndex],
                lastPosition = npc.transform.position,
                isIdling = false,
                walkTimeLeft = UnityEngine.Random.Range(
                    Math.Max(0.5f, _config.WalkPhaseMinSeconds),
                    Math.Max(Math.Max(0.5f, _config.WalkPhaseMinSeconds), _config.WalkPhaseMaxSeconds)
                ),
                idleTimeLeft = 0f
            };
            _npcBrains[npc.net.ID.Value] = brain;
            EnsureTcTacticalContext(tcId, tcPos);

            if (TryProjectToNavmesh(brain.currentTarget, out var startTarget))
                npc.SetDestination(startTarget);

            DebugNpc(brain, npc.net.ID.Value, $"Initial patrol target index={brain.currentIndex} target={brain.currentTarget}");

            var tick = Math.Max(0.2f, _config.PatrolTickInterval);

            var patrolTimer = timer.Repeat(tick, 0, () =>
            {
                if (npc == null || npc.IsDestroyed)
                    return;
                TickGuardBrain(npc, brain, tick);
            });

            _npcTimers[npc.net.ID.Value] = new List<Timer> { patrolTimer };

            var playerId = owner.userID;
            if (!_data.PlayerGuards.ContainsKey(playerId))
                _data.PlayerGuards[playerId] = new Dictionary<ulong, List<ulong>>();

            if (!_data.PlayerGuards[playerId].ContainsKey(tcId))
                _data.PlayerGuards[playerId][tcId] = new List<ulong>();

            if (!_data.PlayerGuards[playerId][tcId].Contains(npc.net.ID.Value))
                _data.PlayerGuards[playerId][tcId].Add(npc.net.ID.Value);
            SaveData();

            ReplyToPlayer(owner, $"Spawned level {level} guard.");
        }


        private BasePlayer FindNearestEnemyPlayer(Vector3 from, ulong npcId, GuardBrainState brain)
        {
            var maxDistance = Math.Max(5f, _config.CombatDetectionRadius);
            BasePlayer best = null;
            var bestScore = float.MinValue;

            foreach (var player in BasePlayer.activePlayerList)
            {
                if (player == null || !player.IsConnected || player.IsDead() || player.IsSleeping() || player.userID == 0)
                    continue;

                if (IsFriendlyTarget(npcId, player.userID))
                    continue;

                var dist = Vector3.Distance(from, player.transform.position);
                if (dist > maxDistance)
                    continue;

                var hasLos = HasLineOfSight(from, player.eyes.position);
                var score = (maxDistance - dist) + (hasLos ? 20f : 0f);

                if (_config.EnableThreatTable)
                {
                    score += UpdateThreatAndGetBonus(brain, player, hasLos, dist);
                }

                if (_config.EnableFocusFire)
                {
                    score += GetFocusFireBonus(brain.tcId, player.userID);
                }

                if (score <= bestScore)
                    continue;

                bestScore = score;
                best = player;
            }

            return best;
        }

        private void TickGuardBrain(NPCPlayer npc, GuardBrainState brain, float tick)
        {
            var npcPos = npc.transform.position;
            var target = FindNearestEnemyPlayer(npcPos, npc.net.ID.Value, brain);

            DebugNpc(brain, npc.net.ID.Value, $"role={brain.role} target={(target != null ? target.displayName + ":" + target.userID : "none")} pos={npcPos}");

            if (target == null && _config.EnableSoundInvestigation && _investigationMemory.TryGetValue(npc.net.ID.Value, out var investigateUntil) && investigateUntil > Time.time)
            {
                if (TryGetTacticalNode(brain.tcId, npcPos, out var investigatePos))
                {
                    DebugNpc(brain, npc.net.ID.Value, $"Investigating sound at {investigatePos}");
                    if (TryGetAvoidanceTarget(npcPos, investigatePos, out var investigateAvoid))
                        npc.SetDestination(investigateAvoid);
                    else
                        npc.SetDestination(investigatePos);

                    brain.lastPosition = npcPos;
                    return;
                }
            }

            if (target != null)
            {
                brain.lastTarget = target;
                brain.lastTargetSeenTime = Time.time;
                if (_config.EnableFocusFire)
                    BroadcastFocusTarget(brain.tcId, target.userID);
            }
            else if (brain.lastTarget != null && Time.time - brain.lastTargetSeenTime <= _config.TargetMemorySeconds && brain.lastTarget.IsConnected && !brain.lastTarget.IsDead())
            {
                target = brain.lastTarget;
            }

            if (target != null)
            {
                brain.isIdling = false;

                if (_config.EnableSoftLeash)
                {
                    var leash = Mathf.Max(8f, _config.PatrolRadius * _config.LeashRadiusMultiplier);
                    if (!InRange(npcPos, brain.tcPos, leash))
                    {
                        DebugNpc(brain, npc.net.ID.Value, $"Soft leash return -> TC {brain.tcPos}");
                        if (TryGetAvoidanceTarget(npcPos, brain.tcPos, out var returnTarget))
                            npc.SetDestination(returnTarget);
                        else
                            npc.SetDestination(brain.tcPos);
                        brain.lastPosition = npcPos;
                        return;
                    }
                }

                if (Time.time >= brain.nextTacticalThinkTime)
                {
                    brain.nextTacticalThinkTime = Time.time + _config.TacticalDecisionInterval;
                    HandleCombatMovement(npc, npcPos, target.transform.position, brain);
                }

                brain.lastPosition = npcPos;
                return;
            }

            HandlePatrolMovement(npc, brain, npcPos, tick);

            if ((npc.transform.position - npcPos).sqrMagnitude < 0.0004f)
            {
                // Nudge recalculation if destination is invalid or movement stalled.
                if (!TryGetAvoidanceTarget(npcPos, brain.currentTarget, out var forceTarget))
                    forceTarget = brain.currentTarget;

                if (TryProjectToNavmesh(forceTarget, out var projected))
                    npc.SetDestination(projected);
            }
        }

        private void HandleCombatMovement(NPCPlayer npc, Vector3 npcPos, Vector3 enemyPos, GuardBrainState brain)
        {
            var distToEnemy = Vector3.Distance(npcPos, enemyPos);
            var healthFrac = npc.MaxHealth() <= 0f ? 1f : npc.Health() / npc.MaxHealth();

            Vector3 combatTarget;
            var reason = "assault";
            if (healthFrac <= _config.RetreatHealthPercent && TryGetRetreatPosition(npcPos, enemyPos, out var retreatPos))
            {
                combatTarget = retreatPos;
                reason = "retreat";
            }
            else if (brain.role == GuardRole.Flanker && TryGetFlankPosition(npcPos, enemyPos, out var roleFlankPos))
            {
                combatTarget = roleFlankPos;
                reason = "role-flank";
            }
            else if (brain.role == GuardRole.Support && _config.UseCoverInDefenseMode && TryGetCoverPosition(npcPos, enemyPos, out var roleCoverPos))
            {
                combatTarget = roleCoverPos;
                reason = "role-cover";
            }
            else if (distToEnemy > Math.Max(1f, _config.AssaultDistance))
            {
                combatTarget = enemyPos;
                if (NavMesh.SamplePosition(combatTarget, out var assaultHit, 4f, NavMesh.AllAreas))
                    combatTarget = assaultHit.position;
                reason = "assault-close";
            }
            else if (TryGetFlankPosition(npcPos, enemyPos, out var flankPos))
            {
                combatTarget = flankPos;
                reason = "fallback-flank";
            }
            else if (_config.UseCoverInDefenseMode && TryGetCoverPosition(npcPos, enemyPos, out var coverPos))
            {
                combatTarget = coverPos;
                reason = "fallback-cover";
            }
            else
            {
                combatTarget = enemyPos;
            }

            if (_config.AvoidFriendlyFireLine && IsFriendlyInFireLane(npcPos, combatTarget, npc.net.ID.Value))
            {
                if (TryGetFlankPosition(npcPos, enemyPos, out var laneSafeFlank))
                {
                    combatTarget = laneSafeFlank;
                    reason += "+lane-safe";
                }
            }

            DebugNpc(brain, npc.net.ID.Value, $"Combat move reason={reason} target={combatTarget} enemy={enemyPos}");

            if (TryGetAvoidanceTarget(npcPos, combatTarget, out var combatAvoidanceTarget))
                npc.SetDestination(combatAvoidanceTarget);
            else
                npc.SetDestination(combatTarget);
        }

        private void HandlePatrolMovement(NPCPlayer npc, GuardBrainState brain, Vector3 npcPos, float tick)
        {
            if (brain.isIdling)
            {
                brain.idleTimeLeft -= tick;
                if (brain.idleTimeLeft > 0f)
                    return;

                brain.isIdling = false;
                brain.walkTimeLeft = UnityEngine.Random.Range(
                    Math.Max(0.5f, _config.WalkPhaseMinSeconds),
                    Math.Max(Math.Max(0.5f, _config.WalkPhaseMinSeconds), _config.WalkPhaseMaxSeconds)
                );
                brain.currentIndex = (brain.currentIndex + 1) % brain.patrolPoints.Count;
                brain.currentTarget = brain.patrolPoints[brain.currentIndex];
                brain.targetMoveTime = 0f;
            }

            var desired = brain.currentTarget;
            if (TryGetAvoidanceTarget(npcPos, brain.currentTarget, out var avoidanceTarget))
                desired = avoidanceTarget;

            if (TryProjectToNavmesh(desired, out var navDesired))
                npc.SetDestination(navDesired);
            else
            {
                brain.currentTarget = GetClosestPatrolPoint(brain.patrolPoints, npcPos);
                DebugNpc(brain, npc.net.ID.Value, $"Patrol destination projection failed. fallbackTarget={brain.currentTarget}");
            }

            var distanceToTarget = Vector3.Distance(npcPos, brain.currentTarget);
            var movedDistance = Vector3.Distance(brain.lastPosition, npcPos);
            var reachedWaypoint = distanceToTarget <= Math.Max(0.5f, _config.WaypointArrivalDistance);
            DebugNpc(brain, npc.net.ID.Value, $"Patrol tick target={brain.currentTarget} dist={distanceToTarget:0.00} moved={movedDistance:0.000}");

            if (movedDistance < _config.StuckDistance && !reachedWaypoint && brain.targetMoveTime >= 2f)
            {
                brain.hardRecoveryTicks++;
                if (brain.hardRecoveryTicks >= _config.HardRecoveryTeleportTicks)
                {
                    if (TryGetSafeTeleportPosition(brain.currentTarget, out var hardRecoverPos))
                    {
                        npc.Teleport(hardRecoverPos);
                        DebugNpc(brain, npc.net.ID.Value, $"Hard recovery teleport to {hardRecoverPos}");
                    }
                    brain.hardRecoveryTicks = 0;
                }
            }
            else
            {
                brain.hardRecoveryTicks = 0;
            }

            brain.walkTimeLeft -= tick;
            brain.targetMoveTime += tick;

            var switchToIdle = reachedWaypoint || brain.walkTimeLeft <= 0f;

            if (movedDistance < 0.03f && !reachedWaypoint)
            {
                brain.waypointStuckChecks++;
                if (brain.waypointStuckChecks >= _config.StuckChecksBeforeWaypointSkip)
                {
                    brain.currentIndex = (brain.currentIndex + 1) % brain.patrolPoints.Count;
                    brain.currentTarget = brain.patrolPoints[brain.currentIndex];
                    brain.targetMoveTime = 0f;
                    brain.waypointStuckChecks = 0;

                    var nudge = npcPos + UnityEngine.Random.insideUnitSphere * 2f;
                    nudge.y = npcPos.y;
                    if (TryProjectToNavmesh(nudge, out var nudgeTarget))
                        npc.SetDestination(nudgeTarget);

                    DebugNpc(brain, npc.net.ID.Value, $"Waypoint skip after low movement. nextIndex={brain.currentIndex}");
                }
            }
            else
            {
                brain.waypointStuckChecks = 0;
            }

            if (brain.targetMoveTime >= Math.Max(5f, _config.MaxMoveToWaypointSeconds))
            {
                brain.currentIndex = (brain.currentIndex + 1) % brain.patrolPoints.Count;
                brain.currentTarget = brain.patrolPoints[brain.currentIndex];
                brain.targetMoveTime = 0f;
            }

            if (_config.EnableAntiStuckTeleport && movedDistance < _config.StuckDistance)
            {
                if (++brain.teleportStuckChecks >= _config.StuckChecksBeforeTeleport)
                {
                    if (TryGetSafeTeleportPosition(brain.currentTarget, out var safePosition))
                    {
                        npc.Teleport(safePosition);
                        DebugNpc(brain, npc.net.ID.Value, $"Anti-stuck teleport to {safePosition}");
                    }

                    brain.teleportStuckChecks = 0;
                }
            }
            else
            {
                brain.teleportStuckChecks = 0;
            }

            if (switchToIdle)
            {
                brain.isIdling = true;
                brain.idleTimeLeft = UnityEngine.Random.Range(
                    Math.Max(0f, _config.IdleAtWaypointMinSeconds),
                    Math.Max(Math.Max(0f, _config.IdleAtWaypointMinSeconds), _config.IdleAtWaypointMaxSeconds)
                );
            }

            brain.lastPosition = npcPos;
        }

        private GuardRole ResolveRoleForNpc(ulong tcId, ulong npcId)
        {
            if (!_config.EnableSquadRoles)
                return GuardRole.Assault;

            var ctx = EnsureTcTacticalContext(tcId, Vector3.zero);
            if (ctx.roles.TryGetValue(npcId, out var role))
                return role;

            var counts = new Dictionary<GuardRole, int>
            {
                [GuardRole.Assault] = 0,
                [GuardRole.Flanker] = 0,
                [GuardRole.Support] = 0
            };

            foreach (var r in ctx.roles.Values)
                counts[r]++;

            role = counts[GuardRole.Assault] <= counts[GuardRole.Flanker] && counts[GuardRole.Assault] <= counts[GuardRole.Support]
                ? GuardRole.Assault
                : counts[GuardRole.Flanker] <= counts[GuardRole.Support]
                    ? GuardRole.Flanker
                    : GuardRole.Support;

            ctx.roles[npcId] = role;
            return role;
        }

        private TcTacticalContext EnsureTcTacticalContext(ulong tcId, Vector3 tcPos)
        {
            if (!_tcTactical.TryGetValue(tcId, out var ctx))
            {
                _tcTactical[tcId] = ctx = new TcTacticalContext();
            }

            if (_config.EnableTacticalNodeCache && ctx.tacticalNodes.Count == 0 && tcPos != Vector3.zero)
            {
                BuildTacticalNodes(tcPos, ctx.tacticalNodes);
            }

            return ctx;
        }

        private void BuildTacticalNodes(Vector3 tcPos, List<Vector3> nodes)
        {
            nodes.Clear();
            var count = Math.Max(4, _config.TacticalNodeCount);
            var radius = Math.Max(4f, _config.PatrolRadius * 0.8f);

            for (var i = 0; i < count; i++)
            {
                var angle = (Mathf.PI * 2f / count) * i;
                var dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                var sample = tcPos + dir * UnityEngine.Random.Range(radius * 0.7f, radius * 1.15f);
                sample.y = tcPos.y + 1f;
                if (NavMesh.SamplePosition(sample, out var hit, 5f, NavMesh.AllAreas))
                    nodes.Add(hit.position);
            }
        }

        private bool TryGetTacticalNode(ulong tcId, Vector3 near, out Vector3 node)
        {
            node = near;
            if (!_tcTactical.TryGetValue(tcId, out var ctx) || ctx.tacticalNodes.Count == 0)
                return false;

            var best = float.MaxValue;
            foreach (var p in ctx.tacticalNodes)
            {
                var d = (p - near).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    node = p;
                }
            }

            if (best >= float.MaxValue)
                return false;

            return TryProjectToNavmesh(node, out node);
        }

        private float UpdateThreatAndGetBonus(GuardBrainState brain, BasePlayer target, bool hasLos, float dist)
        {
            if (!brain.threats.TryGetValue(target.userID, out var threat))
                brain.threats[target.userID] = threat = new GuardThreat();

            threat.score = Mathf.Clamp(threat.score + (hasLos ? 2.5f : 0.6f) + Mathf.Max(0f, 1.8f - (dist / Math.Max(1f, _config.CombatDetectionRadius))), 0f, 25f);
            threat.lastSeen = Time.time;

            foreach (var kv in brain.threats.ToList())
            {
                if (kv.Key == target.userID) continue;
                kv.Value.score = Mathf.Max(0f, kv.Value.score - 0.04f);
                if (Time.time - kv.Value.lastSeen > 20f && kv.Value.score <= 0f)
                    brain.threats.Remove(kv.Key);
            }

            return threat.score;
        }

        private void BroadcastFocusTarget(ulong tcId, ulong targetUserId)
        {
            if (!_tcTactical.TryGetValue(tcId, out var ctx))
                return;

            foreach (var npcId in _npcBrains.Keys)
            {
                if (_npcBrains[npcId].tcId != tcId)
                    continue;

                ctx.focusTargets[npcId] = targetUserId;
                ctx.focusTimes[npcId] = Time.time + _config.FocusFireMemorySeconds;
            }
        }

        private float GetFocusFireBonus(ulong tcId, ulong candidateTarget)
        {
            if (!_tcTactical.TryGetValue(tcId, out var ctx))
                return 0f;

            var bonus = 0f;
            foreach (var focus in ctx.focusTargets.ToList())
            {
                if (!ctx.focusTimes.TryGetValue(focus.Key, out var until) || until <= Time.time)
                {
                    ctx.focusTargets.Remove(focus.Key);
                    ctx.focusTimes.Remove(focus.Key);
                    continue;
                }

                if (focus.Value == candidateTarget)
                    bonus += 3f;
            }

            return bonus;
        }

        private bool IsFriendlyInFireLane(Vector3 from, Vector3 to, ulong shooterNpcId)
        {
            if (!_npcFriendlies.TryGetValue(shooterNpcId, out var friendlies) || friendlies.Count == 0)
                return false;

            var laneWidth = _config.FriendlyFireLaneWidth;
            var segment = to - from;
            var segLen = segment.magnitude;
            if (segLen <= 0.1f)
                return false;

            var segDir = segment / segLen;
            foreach (var p in BasePlayer.activePlayerList)
            {
                if (p == null || p.IsDead() || p.userID == 0 || !friendlies.Contains(p.userID))
                    continue;

                var point = p.transform.position;
                var proj = Vector3.Dot(point - from, segDir);
                if (proj <= 1f || proj >= segLen - 1f)
                    continue;

                var closest = from + segDir * proj;
                if ((closest - point).sqrMagnitude <= laneWidth * laneWidth)
                    return true;
            }

            return false;
        }

        private bool TryGetFlankPosition(Vector3 npcPos, Vector3 enemyPos, out Vector3 flankPosition)
        {
            var toEnemy = (enemyPos - npcPos);
            toEnemy.y = 0f;
            if (toEnemy.sqrMagnitude < 0.01f)
            {
                flankPosition = npcPos;
                return false;
            }

            var lateral = Quaternion.Euler(0f, UnityEngine.Random.value > 0.5f ? 70f : -70f, 0f) * toEnemy.normalized;
            var candidate = enemyPos - lateral * Math.Max(2f, _config.FlankDistance);
            if (NavMesh.SamplePosition(candidate, out var flankHit, 4f, NavMesh.AllAreas))
            {
                flankPosition = flankHit.position;
                return true;
            }

            flankPosition = npcPos;
            return false;
        }

        private bool TryGetRetreatPosition(Vector3 npcPos, Vector3 enemyPos, out Vector3 retreatPosition)
        {
            var away = npcPos - enemyPos;
            away.y = 0f;
            if (away.sqrMagnitude < 0.01f)
            {
                retreatPosition = npcPos;
                return false;
            }

            var retreatDist = Math.Max(_config.PreferredCombatDistance, _config.CoverSeekDistance + 2f);
            var candidate = npcPos + away.normalized * retreatDist;
            if (NavMesh.SamplePosition(candidate, out var retreatHit, 4f, NavMesh.AllAreas))
            {
                retreatPosition = retreatHit.position;
                return true;
            }

            retreatPosition = npcPos;
            return false;
        }

        private bool HasLineOfSight(Vector3 from, Vector3 to)
        {
            var a = from + Vector3.up * _config.LineOfSightHeight;
            var b = to + Vector3.up * 0.1f;
            var dir = b - a;
            var dist = dir.magnitude;
            if (dist <= 0.1f)
                return true;

            return !Physics.Raycast(a, dir.normalized, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }

        private bool TryGetCoverPosition(Vector3 npcPos, Vector3 enemyPos, out Vector3 coverPosition)
        {
            var away = npcPos - enemyPos;
            away.y = 0f;
            if (away.sqrMagnitude < 0.01f)
                away = UnityEngine.Random.insideUnitSphere;

            var dir = away.normalized;
            var seekDistance = Math.Max(2f, _config.CoverSeekDistance);
            var candidate = npcPos + dir * seekDistance;

            if (NavMesh.SamplePosition(candidate, out var hit, 3f, NavMesh.AllAreas))
            {
                coverPosition = hit.position;
                return true;
            }

            coverPosition = npcPos;
            return false;
        }

        private bool TryGetAvoidanceTarget(Vector3 from, Vector3 desired, out Vector3 avoidanceTarget)
        {
            var dir = desired - from;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f)
            {
                avoidanceTarget = desired;
                return false;
            }

            var normalized = dir.normalized;
            var checkDistance = Math.Max(0.5f, _config.ObstacleCheckDistance);
            var rayStart = from + Vector3.up * 0.6f;

            if (!Physics.Raycast(rayStart, normalized, checkDistance))
            {
                avoidanceTarget = desired;
                return false;
            }

            var left = Quaternion.Euler(0f, -45f, 0f) * normalized;
            var right = Quaternion.Euler(0f, 45f, 0f) * normalized;
            var step = Math.Max(1.5f, _config.AvoidanceStepDistance);

            var leftCandidate = from + left * step;
            if (NavMesh.SamplePosition(leftCandidate, out var leftHit, 2.5f, NavMesh.AllAreas))
            {
                avoidanceTarget = leftHit.position;
                return true;
            }

            var rightCandidate = from + right * step;
            if (NavMesh.SamplePosition(rightCandidate, out var rightHit, 2.5f, NavMesh.AllAreas))
            {
                avoidanceTarget = rightHit.position;
                return true;
            }

            var backCandidate = from - normalized * (step * 0.75f);
            if (NavMesh.SamplePosition(backCandidate, out var backHit, 2.5f, NavMesh.AllAreas))
            {
                avoidanceTarget = backHit.position;
                return true;
            }

            avoidanceTarget = desired;
            return false;
        }

        private bool TryGetSafeTeleportPosition(Vector3 nearPosition, out Vector3 safePosition)
        {
            // 1) Prefer NavMesh point near patrol target.
            if (NavMesh.SamplePosition(nearPosition, out var navHit, 6f, NavMesh.AllAreas))
                nearPosition = navHit.position;

            // 2) Snap to physical ground to avoid hovering/underground teleports.
            var rayStart = nearPosition + Vector3.up * Math.Max(10f, _config.TeleportRaycastHeight);
            if (Physics.Raycast(rayStart, Vector3.down, out var hitInfo, _config.TeleportRaycastHeight + 200f))
            {
                safePosition = hitInfo.point + Vector3.up * 0.1f;
                return true;
            }

            // 3) Fallback: keep navmesh/target position with a small upward offset.
            safePosition = nearPosition + Vector3.up * 0.2f;
            return true;
        }

        private bool TryFindValidSpawnPosition(Vector3 playerPos, Vector3 tcPos, out Vector3 spawnPos)
        {
            var candidates = new List<Vector3>
            {
                playerPos,
                tcPos,
                (playerPos + tcPos) * 0.5f
            };

            foreach (var origin in candidates)
            {
                for (var i = 0; i < 18; i++)
                {
                    var dir = UnityEngine.Random.insideUnitSphere;
                    dir.y = 0f;
                    if (dir.sqrMagnitude < 0.001f)
                        continue;

                    var radius = UnityEngine.Random.Range(1.5f, Mathf.Max(2f, _config.PatrolRadius * 0.65f));
                    var probe = origin + dir.normalized * radius;
                    probe.y = origin.y + 1f;

                    if (!NavMesh.SamplePosition(probe, out var hit, 8f, NavMesh.AllAreas))
                        continue;

                    spawnPos = hit.position;
                    return true;
                }
            }

            spawnPos = Vector3.zero;
            return false;
        }

        private void ExtendPatrolPointsFromPosition(Vector3 origin, List<Vector3> points, float minRadius, float maxRadius, int tries)
        {
            for (var i = 0; i < tries && points.Count < 2; i++)
            {
                var dir = UnityEngine.Random.insideUnitSphere;
                dir.y = 0f;
                if (dir.sqrMagnitude < 0.001f)
                    continue;

                var probe = origin + dir.normalized * UnityEngine.Random.Range(minRadius, maxRadius);
                probe.y = origin.y + 1f;
                if (!NavMesh.SamplePosition(probe, out var hit, 10f, NavMesh.AllAreas))
                    continue;

                if (points.Any(p => Vector3.Distance(p, hit.position) < 2f))
                    continue;

                points.Add(hit.position);
            }
        }

        private bool TryProjectToNavmesh(Vector3 target, out Vector3 projected)
        {
            if (NavMesh.SamplePosition(target, out var hit, 5f, NavMesh.AllAreas))
            {
                projected = hit.position;
                return true;
            }

            projected = target;
            return false;
        }

        private Vector3 GetClosestPatrolPoint(List<Vector3> points, Vector3 from)
        {
            if (points == null || points.Count == 0)
                return from;

            var best = points[0];
            var bestDist = (best - from).sqrMagnitude;
            for (var i = 1; i < points.Count; i++)
            {
                var d = (points[i] - from).sqrMagnitude;
                if (d < bestDist)
                {
                    bestDist = d;
                    best = points[i];
                }
            }

            return best;
        }

        private static ulong GetAuthorizedUserId(object authEntry)
        {
            if (authEntry == null)
                return 0UL;

            if (authEntry is ulong ulongId)
                return ulongId;

            var type = authEntry.GetType();

            var userIdProp = type.GetProperty("userid") ?? type.GetProperty("userID") ?? type.GetProperty("UserID");
            if (userIdProp != null && userIdProp.PropertyType == typeof(ulong))
                return (ulong)userIdProp.GetValue(authEntry, null);

            var userIdField = type.GetField("userid") ?? type.GetField("userID") ?? type.GetField("UserID");
            if (userIdField != null && userIdField.FieldType == typeof(ulong))
                return (ulong)userIdField.GetValue(authEntry);

            return 0UL;
        }

        private void SetupNpcGear(NPCPlayer npc, string weaponName)
        {
            if (!string.IsNullOrEmpty(weaponName))
            {
                var weapon = ItemManager.CreateByName(weaponName, 1);
                if (weapon != null)
                    weapon.MoveToContainer(npc.inventory.containerBelt);
            }

            if (!string.IsNullOrEmpty(_config.NpcClothing))
            {
                var clothing = ItemManager.CreateByName(_config.NpcClothing, 1);
                if (clothing != null)
                    clothing.MoveToContainer(npc.inventory.containerWear);
            }
        }

        private List<Vector3> GeneratePatrolPoints(BuildingPrivlidge tc)
        {
            var points = new List<Vector3>();
            var origin = tc.transform.position;

            var desiredCount = Math.Max(2, _config.PatrolPoints);
            var searchAttempts = Math.Max(4, _config.PatrolPointSearchAttempts);
            var primaryRadius = Math.Max(6f, _config.PatrolRadius);
            var fallbackRadius = Math.Max(_config.PatrolRadius + 5f, _config.FallbackPatrolRadius);

            var radii = new[] { primaryRadius, fallbackRadius };
            for (var r = 0; r < radii.Length && points.Count < desiredCount; r++)
            {
                var radius = radii[r];

                for (var i = points.Count; i < desiredCount; i++)
                {
                    var found = false;
                    for (var attempt = 0; attempt < searchAttempts; attempt++)
                    {
                        var dir = UnityEngine.Random.insideUnitSphere;
                        dir.y = 0f;
                        if (dir.sqrMagnitude < 0.001f)
                            continue;

                        var random = origin + dir.normalized * UnityEngine.Random.Range(2f, Math.Max(2f, radius));
                        random.y = origin.y + 1f;

                        NavMeshHit hit;
                        if (!NavMesh.SamplePosition(random, out hit, 8f, NavMesh.AllAreas))
                            continue;

                        if (points.Any(p => Vector3.Distance(p, hit.position) < 2f))
                            continue;

                        points.Add(hit.position);
                        found = true;
                        break;
                    }

                    if (!found)
                        break;
                }
            }

            if (points.Count == 0)
                points.Add(origin + Vector3.up);

            if (points.Count < 2)
            {
                for (var i = 0; i < 4 && points.Count < 2; i++)
                {
                    var angle = (Mathf.PI * 2f / 4f) * i;
                    var dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                    var probe = origin + dir * Math.Max(6f, _config.PatrolRadius * 0.7f);
                    probe.y = origin.y + 1f;
                    if (NavMesh.SamplePosition(probe, out var probeHit, 10f, NavMesh.AllAreas))
                    {
                        if (!points.Any(p => Vector3.Distance(p, probeHit.position) < 2f))
                            points.Add(probeHit.position);
                    }
                }
            }

            return points;
        }

        private void RemoveGuards(BasePlayer player, BuildingPrivlidge tc)
        {
            var playerId = player.userID;
            var tcId = tc.net.ID.Value;

            if (!_data.PlayerGuards.TryGetValue(playerId, out var tcs) || !tcs.TryGetValue(tcId, out var npcIds) || npcIds.Count == 0)
            {
                ReplyToPlayer(player, "No guards to remove for this cupboard.");
                return;
            }

            foreach (var npcId in npcIds.ToList())
            {
                var entity = BaseNetworkable.serverEntities.Find(new NetworkableId(npcId)) as BaseCombatEntity;
                if (entity != null && !entity.IsDestroyed)
                    entity.Kill();
            }

            npcIds.Clear();

            tcs.Remove(tcId);
            if (tcs.Count == 0)
                _data.PlayerGuards.Remove(playerId);

            SaveData();
            ReplyToPlayer(player, "All guards removed from this base.");
        }

        private static bool InRange(Vector3 a, Vector3 b, float distance)
        {
            return (a - b).sqrMagnitude <= distance * distance;
        }

        #endregion
    }
}
