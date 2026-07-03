// Copyright 2025 TIER IV, Inc.
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using Awsim.Common;

namespace Awsim.Usecase.TrafficSimulation
{
    /// <summary>
    /// Component for managing traffic simulators. Traffic manager collets all traffic simulators and manages the spawning process.
    /// - Reproducibility by Seed value
    /// </summary>
    public class TrafficSimulator : MonoBehaviour
    {
        public int Seed => _seed;
        public int MaxVehicleCount => _maxVehicleCount;
        public IReadOnlyList<TrafficSimNpcVehicle> ActiveVehicles => _trafficSimNpcVehicleList;

        [SerializeField, Tooltip("Ego vehicle handler. If not set, the manager creates a dummy ego. This reference is also set automatically when the Ego spawns via the traffic simulator.")]
        Transform _egoVehicle;

        [SerializeField, Tooltip("If enabled, NPC traffic ignores the ego vehicle for right-of-way and spawn-distance checks. Keep the ego active for sensors, but enable this when the parked/hidden ego should not block random traffic.")]
        bool _ignoreEgoVehicleInTrafficSimulation = false;

        [SerializeField, Tooltip("Seed value for random generator.")]
        int _seed;

        [SerializeField]
        TrafficIntersection[] _trafficIntersections;


        [Header("NPC Vehicle Settings")]
        [SerializeField] NpcVehicleConfig _vehicleConfig = NpcVehicleConfig.Default();

        [SerializeField, Tooltip("Obstacle layer for raytracing the collision distances.")]
        LayerMask _obstacleLayerMask;

        [SerializeField, Tooltip("Ground layer for raytracing the collision distances.")]
        LayerMask _groundLayerMask;

        [SerializeField, Tooltip("A maximum number of vehicles that can simultaneously live in the scene. Lowering this value results in less dense traffic but improves the simulator's performance.")]
        int _maxVehicleCount = 40;

        [SerializeField, Tooltip("A minimal distance between the EGO and the NPC to spawn")]
        float _spawnDistanceToEgo = 50.0f;

        [SerializeField, Tooltip("If enabled, random traffic uses all valid TrafficLane components under the TrafficLanes scene object instead of the manually assigned spawnable lane list.")]
        bool _autoCollectSpawnableTrafficLanes = true;

        [SerializeField, Tooltip("If disabled, lanes marked as intersection lanes are not used as spawn points.")]
        bool _includeIntersectionLanesInAutoSpawn = false;

        [SerializeField, Tooltip("TrafficLane numbers in this inclusive range are not used as auto spawn points. Use this to keep observation roads free from pop-in spawns.")]
        bool _excludeTrafficLaneNumberRangeFromAutoSpawn = true;

        [SerializeField]
        int _excludedAutoSpawnTrafficLaneNumberMin = 0;

        [SerializeField]
        int _excludedAutoSpawnTrafficLaneNumberMax = 10;

        [Header("Debug")]
        [SerializeField] protected bool _showGizmos = false;
        [SerializeField] protected bool _showYieldingPhase = false;
        [SerializeField] protected bool _showObstacleChecking = false;
        [SerializeField] protected bool _showSpawnPoints = false;
        [SerializeField] RandomTrafficSimulatorConfiguration[] _randomTrafficSims;
        [SerializeField] RouteTrafficSimulatorConfiguration[] _routeTrafficSims;
        [SerializeField] NpcVehicleSimulator _npcVehicleSimulator;
        List<ITrafficSimulator> _trafficSimulatorNodes;
        Dictionary<NpcVehicleSpawnPoint, Dictionary<ITrafficSimulator, GameObject>> _spawnLanes;
        List<TrafficSimNpcVehicle> _trafficSimNpcVehicleList;

        bool _isTrafficIntersectionInitialized = false;     // TODO: Consider how to reset the traffic simulator without having flags.
        bool _isInitialized = false;
        int _spawnDebugLogCount = 0;
        int _fixedUpdateDebugLogCount = 0;
        int _overlapDebugLogCount = 0;
        const float SpawnClearanceForward = 5.0f;
        const float OverlapDespawnDistance = 2.0f;
        const int MaxSpawnDebugLogCount = 10;
        const int MaxFixedUpdateDebugLogCount = 3;
        const int MaxOverlapDebugLogCount = 10;

        void Start()
        {
            Initialize();
        }

        void Update()
        {
            OnUpdate();
        }

        void FixedUpdate()
        {
            OnFixedUpdate();
        }

        /// <summary>
        /// Adds traffic simulator to the manager.
        /// </summary>
        public void AddTrafficSimulator(ITrafficSimulator simulator)
        {
            _trafficSimulatorNodes.Add(simulator);
        }

        /// <summary>
        /// Clears all NPC vehicles running in simulation.
        /// </summary>
        public void ClearAll()
        {
            _trafficSimulatorNodes?.Clear();
            _npcVehicleSimulator?.ClearAll();
        }

        public void Initialize()
        {
            _trafficSimNpcVehicleList = new List<TrafficSimNpcVehicle>();

            if (!_isTrafficIntersectionInitialized)
            {
                foreach (var e in _trafficIntersections)
                    e.Initialize();
                _isTrafficIntersectionInitialized = true;
            }

            Random.InitState(_seed);

            _spawnLanes = new Dictionary<NpcVehicleSpawnPoint, Dictionary<ITrafficSimulator, GameObject>>();

            var egoVehicleForTrafficRules = _ignoreEgoVehicleInTrafficSimulation ? null : _egoVehicle;
            _npcVehicleSimulator = new NpcVehicleSimulator(_vehicleConfig, _obstacleLayerMask, _groundLayerMask, _maxVehicleCount, egoVehicleForTrafficRules);

            verifyIntegrationEnvironmentElements();
            _trafficSimulatorNodes = new List<ITrafficSimulator>();
            if (_npcVehicleSimulator == null)
            {
                Debug.LogError("Traffic manager requires NPC Vehicle Simulator script.");
                return;
            }

            foreach (var randomTrafficConf in _randomTrafficSims)
            {
                var spawnableTrafficLanes = ResolveSpawnableTrafficLanes(randomTrafficConf);
                Debug.Log(
                    $"{name}: Random traffic config: enabled={randomTrafficConf.EnableSimulation}, " +
                    $"prefabs={randomTrafficConf.TrafficSimNpcVehiclePrefabs?.Length ?? 0}, " +
                    $"spawnable lanes={spawnableTrafficLanes?.Length ?? 0}, " +
                    $"spawn limit={randomTrafficConf.SpawnCountLimit}.");

                RandomTrafficSimulator randomTs = new RandomTrafficSimulator(
                    this.gameObject,
                    randomTrafficConf.TrafficSimNpcVehiclePrefabs,
                    spawnableTrafficLanes,
                    _npcVehicleSimulator,
                    randomTrafficConf.SpawnCountLimit
                );
                randomTs.enabled = randomTrafficConf.EnableSimulation;
                _trafficSimulatorNodes.Add(randomTs);
            }

            foreach (var routeTrafficSimConf in _routeTrafficSims)
            {
                RouteTrafficSimulator routeTs = new RouteTrafficSimulator(
                    this.gameObject,
                    routeTrafficSimConf.TrafficSimNpcVehiclePrefabs,
                    routeTrafficSimConf.RouteLanes,
                    _npcVehicleSimulator,
                    routeTrafficSimConf.SpawnCountLimit
                );
                routeTs.enabled = routeTrafficSimConf.EnableSimulation;
                _trafficSimulatorNodes.Add(routeTs);
            }

            Debug.Log(
                $"{name}: TrafficSimulator initialized. " +
                $"Random configs: {_randomTrafficSims.Length}, route configs: {_routeTrafficSims.Length}, " +
                $"traffic nodes: {_trafficSimulatorNodes.Count}, max vehicles: {_maxVehicleCount}.");

            _isInitialized = true;
        }

        TrafficLane[] ResolveSpawnableTrafficLanes(RandomTrafficSimulatorConfiguration randomTrafficConf)
        {
            if (!_autoCollectSpawnableTrafficLanes)
                return randomTrafficConf.SpawnableTrafficLanes;

            var trafficLanesRoot = GameObject.Find("TrafficLanes");
            if (trafficLanesRoot == null)
            {
                Debug.LogError($"{name}: Auto collect spawnable lanes failed. Object 'TrafficLanes' not found in the scene.");
                return randomTrafficConf.SpawnableTrafficLanes;
            }

            var lanes = trafficLanesRoot
                .GetComponentsInChildren<TrafficLane>(true)
                .Where(IsAutoSpawnableLane)
                .ToArray();

            if (lanes.Length == 0)
            {
                Debug.LogError($"{name}: Auto collect spawnable lanes found no valid TrafficLane.");
                return randomTrafficConf.SpawnableTrafficLanes;
            }

            Debug.Log($"{name}: Auto collected {lanes.Length} spawnable TrafficLane objects.");
            return lanes;
        }

        bool IsAutoSpawnableLane(TrafficLane lane)
        {
            if (lane == null)
                return false;

            if (!_includeIntersectionLanesInAutoSpawn && lane._intersectionLane)
                return false;

            if (_excludeTrafficLaneNumberRangeFromAutoSpawn && TryGetTrafficLaneNumber(lane.name, out var laneNumber))
            {
                var min = Mathf.Min(_excludedAutoSpawnTrafficLaneNumberMin, _excludedAutoSpawnTrafficLaneNumberMax);
                var max = Mathf.Max(_excludedAutoSpawnTrafficLaneNumberMin, _excludedAutoSpawnTrafficLaneNumberMax);
                if (laneNumber >= min && laneNumber <= max)
                    return false;
            }

            return lane.Waypoints != null && lane.Waypoints.Length >= 2;
        }

        bool TryGetTrafficLaneNumber(string laneName, out int laneNumber)
        {
            var match = Regex.Match(laneName, @"\((\d+)\)");
            return int.TryParse(match.Groups.Count > 1 ? match.Groups[1].Value : string.Empty, out laneNumber);
        }

        public void Initialize(int seed, int maxVehicleCount)
        {
            _seed = seed;
            _maxVehicleCount = maxVehicleCount;

            Initialize();
        }

        public void OnFixedUpdate()
        {
            if (!_isInitialized)
                return;

            foreach (var e in _trafficSimNpcVehicleList)
                e.OnFixedUpdate();

            // Manage NPC spawning with the traffic simulators

            // Clear null elements in current list of traffic simulator
            _trafficSimulatorNodes.RemoveAll(item => item == null);
            LogFixedUpdateStatus();

            // Find out which lanes are used by multiple spawners
            // We can easly spawn vehicle on a lane which only one spawner hooked to that lane.
            // If there are multiple spawners for one lane, we need to manage spawning. Without
            // managing, one spawner might overcome all others because of the vehicle size check.
            foreach (var trafficSimulator in _trafficSimulatorNodes)
            {
                if (!trafficSimulator.IsEnabled()) continue;

                trafficSimulator.GetRandomSpawnInfo(out var spawnPoint, out var prefab);
                if (_spawnLanes.ContainsKey(spawnPoint))
                {
                    _spawnLanes[spawnPoint].Add(trafficSimulator, prefab);
                }
                else
                {
                    var tsims = new Dictionary<ITrafficSimulator, GameObject>();
                    tsims.Add(trafficSimulator, prefab);
                    _spawnLanes.Add(spawnPoint, tsims);
                }
            }

            // For lane with single vehicle spawner - just spawn it.
            // For lane with multiple vehicle spawners - make priorities and spawn one by one.
            foreach (var spawnLoc in _spawnLanes)
            {
                TrafficSimNpcVehicle spawnedVehicle;

                if (!_ignoreEgoVehicleInTrafficSimulation && _egoVehicle != null)
                {
                    var distance2D = LaneletGeometryUtility.Distance2D(_egoVehicle.transform.position, spawnLoc.Key.Position);
                    if (distance2D < _spawnDistanceToEgo)
                    {
                        continue;
                    }
                }

                if (spawnLoc.Value.Count == 1)
                {
                    var tsimAndPrefab = spawnLoc.Value.First();
                    var trafficSim = tsimAndPrefab.Key;
                    var prefab = tsimAndPrefab.Value;
                    var trafficSimNpcVehicle = prefab.GetComponent<TrafficSimNpcVehicle>();
                    if (trafficSimNpcVehicle == null)
                    {
                        Debug.LogError($"{name}: NPC prefab '{prefab.name}' does not have a TrafficSimNpcVehicle component.");
                        continue;
                    }

                    if (!HasSpawnClearance(trafficSimNpcVehicle, spawnLoc.Key))
                    {
                        LogSpawnBlocked(prefab, spawnLoc.Key, "another active vehicle is too close to the spawn point.");
                        continue;
                    }

                    if (!NpcVehicleSpawner.IsSpawnable(trafficSimNpcVehicle.NpcVehicle.Bounds, spawnLoc.Key))
                    {
                        LogSpawnBlocked(prefab, spawnLoc.Key, "the physics occupancy check returned false.");
                        continue;
                    }
                    var spawned = trafficSim.Spawn(prefab, spawnLoc.Key, out spawnedVehicle);
                    if (spawned)
                        LogSpawned(prefab, spawnLoc.Key, spawnedVehicle);
                }
                else
                {
                    var priorityTrafficSimList = spawnLoc.Value.OrderByDescending(x => x.Key.GetCurrentPriority());
                    var priorityTrafficSimGo = priorityTrafficSimList.First();
                    var prefab = priorityTrafficSimGo.Value;
                    var trafficSimNpcVehicle = prefab.GetComponent<TrafficSimNpcVehicle>();
                    if (trafficSimNpcVehicle == null)
                    {
                        Debug.LogError($"{name}: NPC prefab '{prefab.name}' does not have a TrafficSimNpcVehicle component.");
                        continue;
                    }

                    if (!HasSpawnClearance(trafficSimNpcVehicle, spawnLoc.Key))
                    {
                        LogSpawnBlocked(prefab, spawnLoc.Key, "another active vehicle is too close to the spawn point.");
                        continue;
                    }

                    if (!NpcVehicleSpawner.IsSpawnable(trafficSimNpcVehicle.NpcVehicle.Bounds, spawnLoc.Key))
                    {
                        LogSpawnBlocked(prefab, spawnLoc.Key, "the physics occupancy check returned false.");
                        continue;
                    }
                    bool spawned = priorityTrafficSimGo.Key.Spawn(prefab, spawnLoc.Key, out spawnedVehicle);
                    if (spawned)
                    {
                        LogSpawned(prefab, spawnLoc.Key, spawnedVehicle);
                        foreach (var rest in priorityTrafficSimList)
                        {
                            rest.Key.IncreasePriority(1);
                        }
                        priorityTrafficSimGo.Key.ResetPriority();
                    }
                }

                if (spawnedVehicle != null)
                    _trafficSimNpcVehicleList.Add(spawnedVehicle);
            }

            _spawnLanes.Clear();
            _npcVehicleSimulator.StepOnce(Time.fixedDeltaTime);

            DespawnOverlappingVehicles();
            Despawn();
        }

        public void OnUpdate()
        {
            if (!_isInitialized)
                return;

            foreach (var e in _trafficIntersections)
                e.OnUpdate();

            foreach (var e in _trafficSimNpcVehicleList)
                e.OnUpdate();
        }

        public void Restart(int newSeed = 0, int newMaxVehicleCount = 10)
        {
            Dispose();

            _seed = newSeed;
            _maxVehicleCount = newMaxVehicleCount;

            Initialize();
        }

        void verifyIntegrationEnvironmentElements()
        {
            GameObject trafficLanesObject = GameObject.Find("TrafficLanes");
            if (trafficLanesObject == null)
            {
                Debug.LogError("VerifyIntegrationEnvironmentElements error: Object 'TrafficLanes' not found in the scene.");
            }

            Transform[] children = trafficLanesObject.GetComponentsInChildren<Transform>();
            HashSet<string> uniqueNames = new HashSet<string>();
            bool isAnyIntersectionLane = false;
            bool isAnyTrafficScript = false;
            foreach (Transform child in children)
            {
                var trafficScript = child.gameObject.GetComponent<TrafficLane>();
                if (trafficScript)
                {
                    isAnyTrafficScript = true;
                    if (trafficScript._intersectionLane)
                    {
                        isAnyIntersectionLane = true;
                    }
                    if (!uniqueNames.Add(child.name))
                    {
                        Debug.LogError("VerifyIntegrationEnvironmentElements error: Found repeated child name in the 'TrafficLanes' object: " + child.name);
                    }
                }
            }
            if (!isAnyIntersectionLane)
            {
                Debug.LogError("VerifyIntegrationEnvironmentElements error: Not found any TrafficLane with 'IntersectionLane' set to true.");
            }
            if (!isAnyTrafficScript)
            {
                Debug.LogError("VerifyIntegrationEnvironmentElements error: Not found any TrafficLane with 'TrafficScript'.");
            }

        }

        void Despawn()
        {
            if (_npcVehicleSimulator == null)
                return;

            foreach (var state in _npcVehicleSimulator.VehicleStates)
            {
                if (state.ShouldDespawn)
                {
                    Object.DestroyImmediate(state.Vehicle.gameObject);
                    _trafficSimNpcVehicleList.Remove(state.Vehicle);
                }
            }
            _npcVehicleSimulator.RemoveInvalidVehicles();
        }

        void DespawnOverlappingVehicles()
        {
            if (_npcVehicleSimulator == null || _trafficSimNpcVehicleList.Count < 2)
                return;

            var vehiclesToRemove = new HashSet<TrafficSimNpcVehicle>();
            for (var i = 0; i < _trafficSimNpcVehicleList.Count; i++)
            {
                var vehicleA = _trafficSimNpcVehicleList[i];
                if (vehicleA == null || vehiclesToRemove.Contains(vehicleA))
                    continue;

                for (var j = i + 1; j < _trafficSimNpcVehicleList.Count; j++)
                {
                    var vehicleB = _trafficSimNpcVehicleList[j];
                    if (vehicleB == null || vehiclesToRemove.Contains(vehicleB))
                        continue;

                    var distance2D = LaneletGeometryUtility.Distance2D(vehicleA.transform.position, vehicleB.transform.position);
                    if (distance2D > OverlapDespawnDistance)
                        continue;

                    vehiclesToRemove.Add(vehicleB);
                    if (_overlapDebugLogCount < MaxOverlapDebugLogCount)
                    {
                        Debug.LogWarning(
                            $"{name}: Despawning overlapping NPC vehicle '{vehicleB.name}' near '{vehicleA.name}'. " +
                            $"2D distance={distance2D:F2}m.");
                        _overlapDebugLogCount++;
                    }
                }
            }

            foreach (var vehicle in vehiclesToRemove)
            {
                _trafficSimNpcVehicleList.Remove(vehicle);
                Object.DestroyImmediate(vehicle.gameObject);
            }

            if (vehiclesToRemove.Count > 0)
                _npcVehicleSimulator.RemoveInvalidVehicles();
        }

        void LogFixedUpdateStatus()
        {
            if (_fixedUpdateDebugLogCount >= MaxFixedUpdateDebugLogCount)
                return;

            Debug.Log(
                $"{name}: Traffic FixedUpdate active. " +
                $"traffic nodes={_trafficSimulatorNodes.Count}, active vehicles={_trafficSimNpcVehicleList.Count}.");
            _fixedUpdateDebugLogCount++;
        }

        void LogSpawned(GameObject prefab, NpcVehicleSpawnPoint spawnPoint, TrafficSimNpcVehicle spawnedVehicle)
        {
            Debug.Log(
                $"{name}: Spawned '{spawnedVehicle.name}' from prefab '{prefab.name}' " +
                $"on lane '{spawnPoint.Lane.name}' at {spawnPoint.Position}.");
        }

        bool HasSpawnClearance(TrafficSimNpcVehicle prefabVehicle, NpcVehicleSpawnPoint spawnPoint)
        {
            var prefabLength = prefabVehicle.NpcVehicle.Bounds.size.z;
            foreach (var activeVehicle in _trafficSimNpcVehicleList)
            {
                if (activeVehicle == null)
                    continue;

                var activeLength = activeVehicle.NpcVehicle.Bounds.size.z;
                var minDistance = (prefabLength + activeLength) * 0.5f + SpawnClearanceForward;
                var distance = LaneletGeometryUtility.Distance2D(activeVehicle.transform.position, spawnPoint.Position);
                if (distance < minDistance)
                    return false;
            }

            return true;
        }

        void LogSpawnBlocked(GameObject prefab, NpcVehicleSpawnPoint spawnPoint, string reason)
        {
            if (_spawnDebugLogCount >= MaxSpawnDebugLogCount)
                return;

            Debug.LogWarning(
                $"{name}: Spawn blocked for prefab '{prefab.name}' on lane '{spawnPoint.Lane.name}' " +
                $"at waypoint {spawnPoint.WaypointIndex}, position {spawnPoint.Position}. " +
                reason);
            _spawnDebugLogCount++;
        }

        void OnDestroy()
        {
            _npcVehicleSimulator?.Dispose();
        }

        void DrawSpawnPoints()
        {
            Gizmos.color = Color.cyan;

            foreach (var randomTrafficConf in _randomTrafficSims)
            {
                foreach (var lane in randomTrafficConf.SpawnableTrafficLanes)
                {
                    if (lane != null)
                        Gizmos.DrawCube(lane.Waypoints[0], new Vector3(2.5f, 0.2f, 2.5f));
                }
            }

            Gizmos.color = Color.magenta;

            foreach (var routeTrafficSimConf in _routeTrafficSims)
            {
                if (routeTrafficSimConf.RouteLanes[0] != null)
                    Gizmos.DrawCube(routeTrafficSimConf.RouteLanes[0].Waypoints[0], new Vector3(2.5f, 0.2f, 2.5f));

            }
        }

        void OnDrawGizmos()
        {
            if (!_showGizmos)
                return;

            var defaultColor = Gizmos.color;
            _npcVehicleSimulator?.ShowGizmos(_showYieldingPhase, _showObstacleChecking);
            if (_showSpawnPoints)
                DrawSpawnPoints();

            Gizmos.color = defaultColor;
        }

        void Dispose()
        {
            _isInitialized = false;
            _npcVehicleSimulator?.Dispose();
            ClearAll();
            Despawn();
            _spawnLanes?.Clear();
        }
    }
}
