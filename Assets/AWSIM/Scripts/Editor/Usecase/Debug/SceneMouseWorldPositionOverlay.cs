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

using UnityEditor;
using UnityEngine;

namespace Awsim.EditorTools.Common
{
    [InitializeOnLoad]
    public static class SceneViewMousePositionOverlay
    {
        const string _enabledEditorPrefsKey = "Awsim.SceneViewMousePositionOverlay.Enabled";
        const float _fallbackPlaneY = 0f;

        static readonly GUIContent _menuContent = new GUIContent("AWSIM/Scene View/Show Mouse World Position");
        static GUIStyle _labelStyle;

        static bool Enabled
        {
            get => EditorPrefs.GetBool(_enabledEditorPrefsKey, true);
            set => EditorPrefs.SetBool(_enabledEditorPrefsKey, value);
        }

        static SceneViewMousePositionOverlay()
        {
            SceneView.duringSceneGui -= OnSceneGui;
            SceneView.duringSceneGui += OnSceneGui;
        }

        [MenuItem("AWSIM/Scene View/Show Mouse World Position")]
        static void Toggle()
        {
            Enabled = !Enabled;
            SceneView.RepaintAll();
        }

        [MenuItem("AWSIM/Scene View/Show Mouse World Position", true)]
        static bool ValidateToggle()
        {
            Menu.SetChecked(_menuContent.text, Enabled);
            return true;
        }

        static void OnSceneGui(SceneView sceneView)
        {
            if (!Enabled || Event.current == null || Event.current.type != EventType.Repaint)
                return;

            var mousePosition = Event.current.mousePosition;
            var ray = HandleUtility.GUIPointToWorldRay(mousePosition);
            if (!TryGetWorldPosition(ray, out var worldPosition, out var source))
                return;

            DrawLabel(mousePosition, worldPosition, source);
        }

        static bool TryGetWorldPosition(Ray ray, out Vector3 worldPosition, out string source)
        {
            if (Physics.Raycast(ray, out var hitInfo, Mathf.Infinity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                worldPosition = hitInfo.point;
                source = hitInfo.collider.name;
                return true;
            }

            var groundPlane = new Plane(Vector3.up, new Vector3(0f, _fallbackPlaneY, 0f));
            if (groundPlane.Raycast(ray, out var enter))
            {
                worldPosition = ray.GetPoint(enter);
                source = $"Y={_fallbackPlaneY:0.###} plane";
                return true;
            }

            worldPosition = default;
            source = string.Empty;
            return false;
        }

        static void DrawLabel(Vector2 mousePosition, Vector3 worldPosition, string source)
        {
            if (_labelStyle == null)
            {
                _labelStyle = new GUIStyle(EditorStyles.helpBox)
                {
                    fontSize = 12,
                    normal = { textColor = Color.white },
                    padding = new RectOffset(8, 8, 6, 6)
                };
            }

            var text =
                $"X {worldPosition.x:0.###}\n" +
                $"Y {worldPosition.y:0.###}\n" +
                $"Z {worldPosition.z:0.###}\n" +
                source;

            var size = _labelStyle.CalcSize(new GUIContent(text));
            var rect = new Rect(mousePosition.x + 16f, mousePosition.y + 16f, size.x + 12f, size.y + 10f);

            Handles.BeginGUI();
            GUI.Box(rect, text, _labelStyle);
            Handles.EndGUI();
        }
    }
}
