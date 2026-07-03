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

using System.Globalization;
using System.Text;
using Awsim.Common;
using Awsim.Usecase.TrafficSimulation;
using RGLUnityPlugin;
using ROS2;
using UnityEngine;

namespace Awsim.Entity
{
    /// <summary>
    /// Publishes scene object ground truth whenever the linked LiDAR produces a point cloud.
    /// </summary>
    [AddComponentMenu("AWSIM/Ground Truth Objects ROS2 Publisher")]
    public class GroundTruthObjectsRos2Publisher : MonoBehaviour
    {
        [SerializeField] LidarSensor _lidarSensor;
        [SerializeField] TrafficSimulator _trafficSimulator;
        [SerializeField] string _topic = "/awsim/ground_truth/objects";
        [SerializeField] string _frameId = "map";
        [SerializeField] bool _filterByLidarView = true;
        [SerializeField, Min(0f)] float _maxDistanceMeters = 80f;
        [SerializeField, Range(1f, 360f)] float _horizontalFovDegrees = 360f;
        [SerializeField, Range(1f, 180f)] float _verticalFovDegrees = 40f;
        [SerializeField] QosSettings _qosSettings = new QosSettings(
            ReliabilityPolicy.QOS_POLICY_RELIABILITY_RELIABLE,
            DurabilityPolicy.QOS_POLICY_DURABILITY_VOLATILE,
            HistoryPolicy.QOS_POLICY_HISTORY_KEEP_LAST,
            5);

        IPublisher<std_msgs.msg.String> _publisher;
        std_msgs.msg.String _message;
        readonly StringBuilder _builder = new StringBuilder(4096);
        MgrsPosition _mgrsPosition;
        bool _publisherWarningLogged;
        int _lastPublishedSec = -1;
        uint _lastPublishedNanosec;

        void Reset()
        {
            _lidarSensor = GetComponent<LidarSensor>();
            _trafficSimulator = FindFirstObjectByType<TrafficSimulator>();
        }

        void Start()
        {
            if (_lidarSensor == null)
                _lidarSensor = GetComponent<LidarSensor>();
            if (_trafficSimulator == null)
                _trafficSimulator = FindFirstObjectByType<TrafficSimulator>();

            if (_lidarSensor == null)
            {
                Debug.LogError($"{nameof(GroundTruthObjectsRos2Publisher)} requires a LidarSensor.");
                enabled = false;
                return;
            }

            _mgrsPosition = FindFirstObjectByType<MgrsPosition>();
            _lidarSensor.onNewData += PublishObjects;
        }

        void OnDestroy()
        {
            if (_lidarSensor != null)
                _lidarSensor.onNewData -= PublishObjects;
            if (_publisher != null)
                AwsimRos2Node.RemovePublisher<std_msgs.msg.String>(_publisher);
        }

        void PublishObjects()
        {
            if (_publisher == null && !TryCreatePublisher())
                return;

            AwsimRos2Node.GetTime(out var sec, out var nanosec);
            if (_lastPublishedSec == sec && _lastPublishedNanosec == nanosec)
                return;

            _lastPublishedSec = sec;
            _lastPublishedNanosec = nanosec;

            _builder.Clear();
            _builder.Append("{\"header\":{\"stamp\":{\"sec\":");
            AppendInt(sec);
            _builder.Append(",\"nanosec\":");
            AppendUInt(nanosec);
            _builder.Append("},\"frame_id\":\"");
            AppendEscaped(_frameId);
            _builder.Append("\"},\"objects\":[");

            var needsComma = false;
            if (_trafficSimulator?.ActiveVehicles != null)
            {
                foreach (var vehicle in _trafficSimulator.ActiveVehicles)
                {
                    if (vehicle == null)
                        continue;

                    var bounds = new Bounds(
                        vehicle.transform.TransformPoint(vehicle.NpcVehicle.Bounds.center),
                        Vector3.Scale(vehicle.NpcVehicle.Bounds.size, vehicle.transform.lossyScale));
                    if (!ShouldPublish(bounds))
                        continue;

                    AppendCommaIfNeeded(ref needsComma);
                    AppendObject(
                        $"vehicle_{vehicle.Id}",
                        "vehicle",
                        vehicle.name,
                        vehicle.transform,
                        bounds.center,
                        bounds.size);
                }
            }

            foreach (var pedestrian in FindObjectsByType<Pedestrian>(FindObjectsSortMode.None))
            {
                if (pedestrian == null)
                    continue;

                var bounds = GetWorldBounds(pedestrian.gameObject);
                if (!ShouldPublish(bounds))
                    continue;

                AppendCommaIfNeeded(ref needsComma);
                AppendObject(
                    $"pedestrian_{pedestrian.GetInstanceID()}",
                    "pedestrian",
                    pedestrian.name,
                    pedestrian.transform,
                    bounds.center,
                    bounds.size);
            }

            _builder.Append("]}");
            _message.Data = _builder.ToString();
            _publisher.Publish(_message);
        }

        bool TryCreatePublisher()
        {
            try
            {
                _publisher = AwsimRos2Node.CreatePublisher<std_msgs.msg.String>(_topic, _qosSettings.GetQosProfile());
                _message = new std_msgs.msg.String();
                return true;
            }
            catch (System.Exception e)
            {
                if (!_publisherWarningLogged)
                {
                    Debug.LogWarning($"{nameof(GroundTruthObjectsRos2Publisher)} could not create ROS2 publisher yet: {e.Message}");
                    _publisherWarningLogged = true;
                }
                return false;
            }
        }

        Bounds GetWorldBounds(GameObject target)
        {
            var collider = target.GetComponentInChildren<Collider>();
            if (collider != null)
                return collider.bounds;

            var renderer = target.GetComponentInChildren<Renderer>();
            if (renderer != null)
                return renderer.bounds;

            return new Bounds(target.transform.position, target.transform.lossyScale);
        }

        bool ShouldPublish(Bounds bounds)
        {
            if (!_filterByLidarView || _lidarSensor == null)
                return true;

            var lidarTransform = _lidarSensor.transform;
            var lidarPosition = lidarTransform.position;
            var closestPoint = bounds.ClosestPoint(lidarPosition);
            var closestDistance = Vector3.Distance(lidarPosition, closestPoint);
            if (_maxDistanceMeters > 0f && closestDistance > _maxDistanceMeters)
                return false;

            if (_horizontalFovDegrees >= 359.9f && _verticalFovDegrees >= 179.9f)
                return true;

            var localCenter = lidarTransform.InverseTransformPoint(bounds.center);
            var horizontalDistance = new Vector2(localCenter.x, localCenter.z).magnitude;
            if (horizontalDistance <= Mathf.Epsilon)
                return true;

            if (_horizontalFovDegrees < 359.9f)
            {
                var horizontalAngle = Mathf.Atan2(localCenter.x, localCenter.z) * Mathf.Rad2Deg;
                if (Mathf.Abs(Mathf.DeltaAngle(0f, horizontalAngle)) > _horizontalFovDegrees * 0.5f)
                    return false;
            }

            var verticalAngle = Mathf.Atan2(localCenter.y, horizontalDistance) * Mathf.Rad2Deg;
            return Mathf.Abs(verticalAngle) <= _verticalFovDegrees * 0.5f;
        }

        void AppendObject(string id, string type, string name, Transform transform, Vector3 unityCenter, Vector3 unitySize)
        {
            var rosPosition = Ros2Utility.UnityToRos2Position(unityCenter);
            if (_mgrsPosition != null)
                rosPosition += _mgrsPosition.Mgrs.Position;

            var rosRotation = Ros2Utility.UnityToRosRotation(transform.rotation);
            var rosSize = Ros2Utility.UnityToRos2Scale(unitySize);

            _builder.Append("{\"id\":\"");
            AppendEscaped(id);
            _builder.Append("\",\"type\":\"");
            AppendEscaped(type);
            _builder.Append("\",\"name\":\"");
            AppendEscaped(name);
            _builder.Append("\",\"pose\":{\"position\":");
            AppendVector3(rosPosition);
            _builder.Append(",\"orientation\":");
            AppendQuaternion(rosRotation);
            _builder.Append("},\"shape\":{\"type\":\"box\",\"dimensions\":");
            AppendVector3(rosSize);
            _builder.Append("}}");
        }

        void AppendCommaIfNeeded(ref bool needsComma)
        {
            if (needsComma)
                _builder.Append(",");
            needsComma = true;
        }

        void AppendVector3(Vector3 value)
        {
            _builder.Append("{\"x\":");
            AppendFloat(value.x);
            _builder.Append(",\"y\":");
            AppendFloat(value.y);
            _builder.Append(",\"z\":");
            AppendFloat(value.z);
            _builder.Append("}");
        }

        void AppendQuaternion(Quaternion value)
        {
            _builder.Append("{\"x\":");
            AppendFloat(value.x);
            _builder.Append(",\"y\":");
            AppendFloat(value.y);
            _builder.Append(",\"z\":");
            AppendFloat(value.z);
            _builder.Append(",\"w\":");
            AppendFloat(value.w);
            _builder.Append("}");
        }

        void AppendEscaped(string value)
        {
            if (string.IsNullOrEmpty(value))
                return;

            foreach (var c in value)
            {
                switch (c)
                {
                    case '\\':
                        _builder.Append("\\\\");
                        break;
                    case '"':
                        _builder.Append("\\\"");
                        break;
                    case '\n':
                        _builder.Append("\\n");
                        break;
                    case '\r':
                        _builder.Append("\\r");
                        break;
                    case '\t':
                        _builder.Append("\\t");
                        break;
                    default:
                        _builder.Append(c);
                        break;
                }
            }
        }

        void AppendFloat(float value)
        {
            _builder.Append(value.ToString("G9", CultureInfo.InvariantCulture));
        }

        void AppendInt(int value)
        {
            _builder.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        void AppendUInt(uint value)
        {
            _builder.Append(value.ToString(CultureInfo.InvariantCulture));
        }
    }
}
