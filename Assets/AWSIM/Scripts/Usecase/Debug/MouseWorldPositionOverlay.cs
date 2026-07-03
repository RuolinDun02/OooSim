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

using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Awsim.Usecase.DebugTools
{
    public class MouseWorldPositionOverlay : MonoBehaviour
    {
        [SerializeField] bool _visible = true;
        [SerializeField] KeyCode _legacyToggleKey = KeyCode.F8;
        [SerializeField] float _raycastDistance = 10000f;
        [SerializeField] LayerMask _raycastLayerMask = Physics.DefaultRaycastLayers;

        GUIStyle _boxStyle;
        GUIStyle _labelStyle;
        Vector2 _mousePosition;
        Vector3 _worldPosition;
        string _hitObjectName = "None";
        bool _hasWorldPosition;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void CreateOverlay()
        {
            if (FindObjectOfType<MouseWorldPositionOverlay>() != null)
                return;

            var obj = new GameObject("MouseWorldPositionOverlay");
            DontDestroyOnLoad(obj);
            obj.AddComponent<MouseWorldPositionOverlay>();
        }

        void Update()
        {
            if (WasTogglePressed())
                _visible = !_visible;

            UpdateMouseWorldPosition();
        }

        void OnGUI()
        {
            if (!_visible)
                return;

            EnsureStyles();

            const float width = 430f;
            const float height = 106f;
            GUILayout.BeginArea(new Rect(12f, 12f, width, height), _boxStyle);
            GUILayout.Label("Mouse Position  (F8 hide/show)", _labelStyle);
            GUILayout.Label($"Screen: x={_mousePosition.x:F1}, y={_mousePosition.y:F1}", _labelStyle);

            if (_hasWorldPosition)
            {
                GUILayout.Label(
                    $"World:  x={_worldPosition.x:F3}, y={_worldPosition.y:F3}, z={_worldPosition.z:F3}",
                    _labelStyle);
                GUILayout.Label($"Hit:    {_hitObjectName}", _labelStyle);
            }
            else
            {
                GUILayout.Label("World:  no camera / no ground-plane intersection", _labelStyle);
                GUILayout.Label("Hit:    None", _labelStyle);
            }

            GUILayout.EndArea();
        }

        void UpdateMouseWorldPosition()
        {
            _mousePosition = GetMousePosition();
            _hasWorldPosition = false;
            _hitObjectName = "None";

            var camera = Camera.main;
            if (camera == null)
                camera = FindObjectOfType<Camera>();

            if (camera == null)
                return;

            var ray = camera.ScreenPointToRay(_mousePosition);
            if (Physics.Raycast(ray, out var hit, _raycastDistance, _raycastLayerMask, QueryTriggerInteraction.Ignore))
            {
                _worldPosition = hit.point;
                _hitObjectName = hit.collider.gameObject.name;
                _hasWorldPosition = true;
                return;
            }

            var groundPlane = new Plane(Vector3.up, Vector3.zero);
            if (groundPlane.Raycast(ray, out var distance))
            {
                _worldPosition = ray.GetPoint(distance);
                _hitObjectName = "Y=0 plane";
                _hasWorldPosition = true;
            }
        }

        Vector2 GetMousePosition()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
#else
            return UnityEngine.Input.mousePosition;
#endif
        }

        bool WasTogglePressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame;
#else
            return UnityEngine.Input.GetKeyDown(_legacyToggleKey);
#endif
        }

        void EnsureStyles()
        {
            if (_boxStyle != null)
                return;

            _boxStyle = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.UpperLeft,
                padding = new RectOffset(10, 10, 8, 8)
            };

            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                normal = { textColor = Color.white }
            };
        }
    }
}
