// Copyright 2026 TIER IV, Inc.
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

using System;
using System.Collections.Generic;
using Awsim.Entity;
using Awsim.Usecase.TrafficSimulation;
using UnityEngine;

namespace Awsim.Usecase.PedestrianSimulation
{
    public class RandomPedestrianManager : MonoBehaviour
    {
        [Serializable]
        public class PedestrianRoute
        {
            public string Name;
            public Transform[] Waypoints;
        }

        class ActivePedestrian
        {
            public Pedestrian Pedestrian;
            public PedestrianRoute Route;
            public TrafficLane Lane;
            public int TargetIndex;
            public int LaneHopCount;
        }

        [SerializeField] GameObject[] _pedestrianPrefabs;
        [Header("Pedestrian lane graph routes")]
        [SerializeField, Tooltip("Pedestrian spawn lanes. If this list is not empty, pedestrians follow these pedestrian lane waypoints and randomly continue through NextLanes.")]
        TrafficLane[] _pedestrianSpawnLanes;
        [SerializeField, Tooltip("Maximum number of connected lanes a pedestrian can walk before despawning.")]
        int _maxLaneHops = 8;

        [Header("Simple transform routes")]
        [SerializeField] PedestrianRoute[] _routes;

        [Header("Spawn and movement")]
        [SerializeField] int _maxPedestrianCount = 10;
        [SerializeField] float _spawnInterval = 2.0f;
        [SerializeField] float _walkSpeed = 1.4f;
        [SerializeField] float _turnSpeed = 8.0f;
        [SerializeField] float _reachDistance = 0.3f;
        [SerializeField] Transform _parent;
        [SerializeField, Tooltip("Pedestrians pause before entering this margin around an NPC vehicle.")]
        float _vehicleSafetyMargin = 0.75f;
        [SerializeField, Tooltip("Seconds of vehicle motion included when deciding whether a pedestrian may step into its path.")]
        float _vehiclePredictionTime = 1.25f;

        readonly List<ActivePedestrian> _activePedestrians = new List<ActivePedestrian>();
        TrafficSimulator _trafficSimulator;
        float _spawnTimer;
        int _spawnDebugLogCount;
        const int MaxSpawnDebugLogCount = 10;

        void Start()
        {
            if (_parent == null)
                _parent = transform;

            _trafficSimulator = FindFirstObjectByType<TrafficSimulator>();

            Debug.Log(
                $"{name}: RandomPedestrianManager started. " +
                $"prefabs={_pedestrianPrefabs?.Length ?? 0}, " +
                $"spawn lanes={GetValidLanes(_pedestrianSpawnLanes).Count}, " +
                $"max pedestrians={_maxPedestrianCount}.");
        }

        void Update()
        {
            foreach (var activePedestrian in _activePedestrians)
                activePedestrian.Pedestrian.OnUpdate();
        }

        void FixedUpdate()
        {
            SpawnIfNeeded();

            for (var i = _activePedestrians.Count - 1; i >= 0; i--)
            {
                var activePedestrian = _activePedestrians[i];
                if (!MovePedestrian(activePedestrian))
                {
                    Destroy(activePedestrian.Pedestrian.gameObject);
                    _activePedestrians.RemoveAt(i);
                }
            }
        }

        void SpawnIfNeeded()
        {
            _spawnTimer += Time.fixedDeltaTime;
            if (_spawnTimer < _spawnInterval)
                return;

            _spawnTimer = 0f;
            if (_activePedestrians.Count >= _maxPedestrianCount)
                return;

            var prefab = GetRandomPedestrianPrefab();
            if (prefab == null)
                return;

            var pedestrian = prefab.GetComponent<Pedestrian>();
            if (pedestrian == null)
            {
                Debug.LogError($"{name}: Pedestrian prefab '{prefab.name}' does not have a Pedestrian component.");
                return;
            }

            if (TrySpawnOnTrafficLane(prefab, out var lanePedestrian))
            {
                _activePedestrians.Add(lanePedestrian);
                LogSpawned(lanePedestrian.Pedestrian, lanePedestrian.Lane);
                return;
            }

            var route = GetRandomRoute();
            if (route == null)
                return;

            var spawnPosition = route.Waypoints[0].position;
            var spawnRotation = GetRouteRotation(route, 0);
            var obj = Instantiate(prefab, spawnPosition, spawnRotation, _parent);
            obj.name = $"{prefab.name}_{Time.frameCount}";

            var spawnedPedestrian = obj.GetComponent<Pedestrian>();
            spawnedPedestrian.Initialize();
            EnsurePedestrianCollider(spawnedPedestrian);
            spawnedPedestrian.PoseInput = new Pose(spawnPosition, spawnRotation);

            _activePedestrians.Add(new ActivePedestrian
            {
                Pedestrian = spawnedPedestrian,
                Route = route,
                TargetIndex = 1
            });
            LogSpawned(spawnedPedestrian, route.Name);
        }

        bool MovePedestrian(ActivePedestrian activePedestrian)
        {
            var route = activePedestrian.Route;
            if (activePedestrian.Lane != null)
                return MovePedestrianOnTrafficLane(activePedestrian);

            if (route == null || activePedestrian.TargetIndex >= route.Waypoints.Length)
                return false;

            var pedestrian = activePedestrian.Pedestrian;
            var currentPose = pedestrian.PoseInput;
            var targetPosition = route.Waypoints[activePedestrian.TargetIndex].position;
            var toTarget = targetPosition - currentPose.position;
            toTarget.y = 0f;

            if (toTarget.magnitude <= _reachDistance)
            {
                activePedestrian.TargetIndex++;
                return activePedestrian.TargetIndex < route.Waypoints.Length;
            }

            var direction = toTarget.normalized;
            var nextPosition = Vector3.MoveTowards(
                currentPose.position,
                targetPosition,
                _walkSpeed * Time.fixedDeltaTime);
            var targetRotation = Quaternion.LookRotation(direction, Vector3.up);
            var nextRotation = Quaternion.Slerp(
                currentPose.rotation,
                targetRotation,
                _turnSpeed * Time.fixedDeltaTime);

            if (WouldEnterVehicle(nextPosition))
            {
                pedestrian.OnFixedUpdate();
                return true;
            }

            pedestrian.PoseInput = new Pose(nextPosition, nextRotation);
            pedestrian.OnFixedUpdate();
            return true;
        }

        bool TrySpawnOnTrafficLane(GameObject prefab, out ActivePedestrian activePedestrian)
        {
            activePedestrian = null;

            var lane = GetRandomSpawnLane();
            if (lane == null)
                return false;

            var spawnPosition = lane.Waypoints[0];
            var spawnRotation = GetLaneRotation(lane, 0);
            var obj = Instantiate(prefab, spawnPosition, spawnRotation, _parent);
            obj.name = $"{prefab.name}_{Time.frameCount}";

            var spawnedPedestrian = obj.GetComponent<Pedestrian>();
            spawnedPedestrian.Initialize();
            EnsurePedestrianCollider(spawnedPedestrian);
            spawnedPedestrian.PoseInput = new Pose(spawnPosition, spawnRotation);

            activePedestrian = new ActivePedestrian
            {
                Pedestrian = spawnedPedestrian,
                Lane = lane,
                TargetIndex = 1,
                LaneHopCount = 0
            };
            return true;
        }

        bool MovePedestrianOnTrafficLane(ActivePedestrian activePedestrian)
        {
            var lane = activePedestrian.Lane;
            if (lane == null || lane.Waypoints == null || lane.Waypoints.Length < 2)
                return false;

            if (activePedestrian.TargetIndex >= lane.Waypoints.Length)
                return TryMoveToNextLane(activePedestrian);

            var targetPosition = lane.Waypoints[activePedestrian.TargetIndex];
            if (!MovePedestrianTo(activePedestrian.Pedestrian, targetPosition))
                return false;

            var currentPose = activePedestrian.Pedestrian.PoseInput;
            var toTarget = targetPosition - currentPose.position;
            toTarget.y = 0f;
            if (toTarget.magnitude <= _reachDistance)
                activePedestrian.TargetIndex++;

            return true;
        }

        bool TryMoveToNextLane(ActivePedestrian activePedestrian)
        {
            activePedestrian.LaneHopCount++;
            if (activePedestrian.LaneHopCount >= _maxLaneHops)
                return false;

            var nextLane = GetRandomNextLane(activePedestrian.Lane);
            if (nextLane == null)
                return false;

            activePedestrian.Lane = nextLane;
            activePedestrian.TargetIndex = 1;
            activePedestrian.Pedestrian.PoseInput = new Pose(
                nextLane.Waypoints[0],
                GetLaneRotation(nextLane, 0));
            return true;
        }

        bool MovePedestrianTo(Pedestrian pedestrian, Vector3 targetPosition)
        {
            var currentPose = pedestrian.PoseInput;
            var toTarget = targetPosition - currentPose.position;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude <= 0.0001f)
                return true;

            var direction = toTarget.normalized;
            var nextPosition = Vector3.MoveTowards(
                currentPose.position,
                targetPosition,
                _walkSpeed * Time.fixedDeltaTime);
            var targetRotation = Quaternion.LookRotation(direction, Vector3.up);
            var nextRotation = Quaternion.Slerp(
                currentPose.rotation,
                targetRotation,
                _turnSpeed * Time.fixedDeltaTime);

            if (WouldEnterVehicle(nextPosition))
            {
                pedestrian.OnFixedUpdate();
                return true;
            }

            pedestrian.PoseInput = new Pose(nextPosition, nextRotation);
            pedestrian.OnFixedUpdate();
            return true;
        }

        bool WouldEnterVehicle(Vector3 pedestrianPosition)
        {
            if (_trafficSimulator == null || _trafficSimulator.ActiveVehicles == null)
                return false;

            foreach (var vehicle in _trafficSimulator.ActiveVehicles)
            {
                if (vehicle == null || vehicle.NpcVehicle == null)
                    continue;

                var bounds = vehicle.NpcVehicle.Bounds;
                var vehicleTransform = vehicle.NpcVehicle.transform;
                var localPosition = Quaternion.Inverse(vehicleTransform.rotation)
                    * (pedestrianPosition - vehicleTransform.position);
                var offset = localPosition - bounds.center;

                // Include the distance the vehicle can cover shortly.  Checking only the
                // current bounds lets a pedestrian take one step into the lane just after
                // a stopped vehicle starts moving.
                var rigidbody = vehicle.NpcVehicle.GetComponent<Rigidbody>();
                var localVelocity = rigidbody == null
                    ? Vector3.zero
                    : Quaternion.Inverse(vehicleTransform.rotation) * rigidbody.linearVelocity;
                var predictedForwardTravel = Mathf.Max(0f, localVelocity.z) * _vehiclePredictionTime;
                var predictedBackwardTravel = Mathf.Max(0f, -localVelocity.z) * _vehiclePredictionTime;
                var minZ = -bounds.extents.z - _vehicleSafetyMargin - predictedBackwardTravel;
                var maxZ = bounds.extents.z + _vehicleSafetyMargin + predictedForwardTravel;

                if (Mathf.Abs(offset.x) <= bounds.extents.x + _vehicleSafetyMargin
                    && offset.z >= minZ
                    && offset.z <= maxZ
                    && Mathf.Abs(offset.y) <= bounds.extents.y + 1f)
                    return true;
            }

            return false;
        }

        GameObject GetRandomPedestrianPrefab()
        {
            if (_pedestrianPrefabs == null || _pedestrianPrefabs.Length == 0)
                return null;

            return _pedestrianPrefabs[UnityEngine.Random.Range(0, _pedestrianPrefabs.Length)];
        }

        TrafficLane GetRandomSpawnLane()
        {
            var validLanes = GetValidLanes(_pedestrianSpawnLanes);
            return validLanes.Count == 0
                ? null
                : validLanes[UnityEngine.Random.Range(0, validLanes.Count)];
        }

        TrafficLane GetRandomNextLane(TrafficLane lane)
        {
            if (lane == null)
                return null;

            var validLanes = GetValidLanes(lane.NextLanes);
            return validLanes.Count == 0
                ? null
                : validLanes[UnityEngine.Random.Range(0, validLanes.Count)];
        }

        List<TrafficLane> GetValidLanes(IEnumerable<TrafficLane> lanes)
        {
            var validLanes = new List<TrafficLane>();
            if (lanes == null)
                return validLanes;

            foreach (var lane in lanes)
            {
                if (lane?.Waypoints == null || lane.Waypoints.Length < 2)
                    continue;

                if (!IsPedestrianLane(lane))
                    continue;

                validLanes.Add(lane);
            }

            return validLanes;
        }

        bool IsPedestrianLane(TrafficLane lane)
        {
            var current = lane.transform;
            while (current != null)
            {
                if (current.name.Contains("Pedestrian"))
                    return true;

                current = current.parent;
            }

            return false;
        }

        PedestrianRoute GetRandomRoute()
        {
            if (_routes == null || _routes.Length == 0)
                return null;

            var validRoutes = new List<PedestrianRoute>();
            foreach (var route in _routes)
            {
                if (route?.Waypoints == null || route.Waypoints.Length < 2)
                    continue;

                var valid = true;
                foreach (var waypoint in route.Waypoints)
                {
                    if (waypoint == null)
                    {
                        valid = false;
                        break;
                    }
                }

                if (valid)
                    validRoutes.Add(route);
            }

            if (validRoutes.Count == 0)
                return null;

            return validRoutes[UnityEngine.Random.Range(0, validRoutes.Count)];
        }

        Quaternion GetRouteRotation(PedestrianRoute route, int fromIndex)
        {
            if (route.Waypoints.Length <= fromIndex + 1)
                return Quaternion.identity;

            var direction = route.Waypoints[fromIndex + 1].position - route.Waypoints[fromIndex].position;
            direction.y = 0f;
            return direction.sqrMagnitude > 0f
                ? Quaternion.LookRotation(direction.normalized, Vector3.up)
                : Quaternion.identity;
        }

        Quaternion GetLaneRotation(TrafficLane lane, int fromIndex)
        {
            if (lane == null || lane.Waypoints == null || lane.Waypoints.Length <= fromIndex + 1)
                return Quaternion.identity;

            var direction = lane.Waypoints[fromIndex + 1] - lane.Waypoints[fromIndex];
            direction.y = 0f;
            return direction.sqrMagnitude > 0f
                ? Quaternion.LookRotation(direction.normalized, Vector3.up)
                : Quaternion.identity;
        }

        void EnsurePedestrianCollider(Pedestrian pedestrian)
        {
            var colliders = pedestrian.GetComponentsInChildren<Collider>(true);
            if (colliders.Length > 0)
            {
                // A solid collider on any animated child can still transfer a large
                // impulse to a vehicle, even when the root collider is a trigger.
                foreach (var collider in colliders)
                    collider.isTrigger = true;
                return;
            }

            var capsuleCollider = pedestrian.gameObject.AddComponent<CapsuleCollider>();
            capsuleCollider.center = new Vector3(0f, 0.9f, 0f);
            capsuleCollider.radius = 0.35f;
            capsuleCollider.height = 1.8f;
            capsuleCollider.direction = 1;
            // Vehicle perception still sees triggers, without a kinematic pedestrian
            // applying forces that can overturn a vehicle.
            capsuleCollider.isTrigger = true;
        }

        void LogSpawned(Pedestrian pedestrian, TrafficLane lane)
        {
            if (_spawnDebugLogCount >= MaxSpawnDebugLogCount)
                return;

            Debug.Log($"{name}: Spawned pedestrian '{pedestrian.name}' on lane '{lane.name}'.");
            _spawnDebugLogCount++;
        }

        void LogSpawned(Pedestrian pedestrian, string routeName)
        {
            if (_spawnDebugLogCount >= MaxSpawnDebugLogCount)
                return;

            Debug.Log($"{name}: Spawned pedestrian '{pedestrian.name}' on route '{routeName}'.");
            _spawnDebugLogCount++;
        }
    }
}
