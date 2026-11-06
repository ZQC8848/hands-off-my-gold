using UnityEngine;
using UnityEditor;
using System.Linq;
using System.Collections.Generic;

namespace CapsuleCharacter.EditorTools
{
    public class CharacterCustomizerWindow : EditorWindow
    {
        #region Fields
        private CharacterDataSO dataConfig;
        private Vector3 originalCamPos;
        private Quaternion originalCamRot;
        private bool cameraChanged = false;

        private bool lockBody = false, lockFace = false, lockHat = false, lockBlendShapes = false;

        private static GameObject spawnedCharacter;
        private Material[] bodyMaterials, faceMaterials;
        private GameObject[] hatObjects;
        private List<GameObject> instantiatedHats = new List<GameObject>();

        private int bodyIndex = 0, faceIndex = 0, hatIndex = 0;
        private string characterName = "";
        private bool isLoading = false;

        private Vector2 blendScroll;
        private Vector2 windowScroll;
        private SkinnedMeshRenderer blendRenderer;
        private float[] blendValues;
        private string[] blendNames;

        private Texture2D iconLockOn, iconLockOff, iconArrowLeft, iconArrowRight, iconResetCam;
        private Texture2D iconCheck;
        private GUIStyle titleStyle;
        private GUIStyle subTitleStyle;
        private GUIStyle sectionTitleStyle;
        private GUIStyle selectorValueStyle;
        private GUIStyle helpBoxStyle;
        private GUIStyle flatMiniButtonStyle;
        #endregion

        [MenuItem("Tools/Pack_PartyCharacters/Customization Window")]
        public static void ShowWindow()
        {
            var window = GetWindow<CharacterCustomizerWindow>("Character Customization");
            window.minSize = new Vector2(400, 650);
            window.InitializeWindow();
        }

        private void InitializeWindow()
        {
            isLoading = true;
            SpawnCharacterFromSO();
        }

        #region Unity Lifecycle
        private void OnEnable() { }
        private void OnDisable()
        {
            CleanupSpawnedCharacter();
        }

        private void EnsureStyles()
        {
            if (titleStyle == null)
            {
                titleStyle = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 14 };
                titleStyle.hover = titleStyle.normal;
                titleStyle.focused = titleStyle.normal;
                titleStyle.active = titleStyle.normal;
            }
            if (subTitleStyle == null)
            {
                subTitleStyle = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter, fontSize = 10, normal = { textColor = new Color(0.8f, 0.85f, 0.9f, 0.9f) } };
                subTitleStyle.hover = subTitleStyle.normal;
                subTitleStyle.focused = subTitleStyle.normal;
                subTitleStyle.active = subTitleStyle.normal;
            }
            if (sectionTitleStyle == null)
            {
                sectionTitleStyle = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 12 };
                sectionTitleStyle.hover = sectionTitleStyle.normal;
                sectionTitleStyle.focused = sectionTitleStyle.normal;
                sectionTitleStyle.active = sectionTitleStyle.normal;
            }
            if (selectorValueStyle == null)
            {
                selectorValueStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fixedWidth = 160, fontSize = 12, normal = { textColor = Color.white } };
                selectorValueStyle.hover = selectorValueStyle.normal;
                selectorValueStyle.focused = selectorValueStyle.normal;
                selectorValueStyle.active = selectorValueStyle.normal;
            }
            if (helpBoxStyle == null)
                helpBoxStyle = new GUIStyle(EditorStyles.helpBox) { fontSize = 10 };
            if (flatMiniButtonStyle == null)
            {
                flatMiniButtonStyle = new GUIStyle(EditorStyles.miniButton);
            }
        }
        #endregion

        #region Core Logic
        void SpawnCharacterFromSO()
        {
            if (dataConfig == null)
            {
                string[] guids = AssetDatabase.FindAssets("t:CharacterDataSO");
                if (guids.Length > 0)
                    dataConfig = AssetDatabase.LoadAssetAtPath<CharacterDataSO>(AssetDatabase.GUIDToAssetPath(guids[0]));
            }

            if (dataConfig == null || dataConfig.characterPrefab == null) { isLoading = false; return; }

            var existing = GameObject.Find("Character_Customize");
            if (existing != null) DestroyImmediate(existing);

            spawnedCharacter = (GameObject)PrefabUtility.InstantiatePrefab(dataConfig.characterPrefab);
            spawnedCharacter.name = "Character_Customize";

            LoadCharacterData();
            RandomizeCharacter();
            FocusCameraOnCharacter();
        }

        void LoadCharacterData()
        {
            if (spawnedCharacter == null || dataConfig == null) return;

            bodyMaterials = dataConfig.bodyMaterials;
            faceMaterials = dataConfig.faceMaterials;
            hatObjects = dataConfig.hatPrefabs;

            blendRenderer = spawnedCharacter.GetComponentsInChildren<SkinnedMeshRenderer>()
                .FirstOrDefault(r => r.sharedMesh != null && r.sharedMesh.blendShapeCount > 0);

            if (blendRenderer != null)
            {
                int count = blendRenderer.sharedMesh.blendShapeCount;
                blendValues = new float[count];
                blendNames = new string[count];
                for (int i = 0; i < count; i++)
                {
                    blendNames[i] = blendRenderer.sharedMesh.GetBlendShapeName(i);
                    blendValues[i] = blendRenderer.GetBlendShapeWeight(i);
                }
            }

            instantiatedHats.Clear();
            Transform headTarget = FindChildRecursive(spawnedCharacter.transform, "customize_objects");
            if (headTarget != null && hatObjects != null)
            {
                foreach (var hatPrefab in hatObjects)
                {
                    if (hatPrefab == null) continue;
                    var hatInstance = (GameObject)PrefabUtility.InstantiatePrefab(hatPrefab);
                    hatInstance.transform.SetParent(headTarget, false);
                    hatInstance.SetActive(false);
                    instantiatedHats.Add(hatInstance);
                }
            }

            LoadIcons();
            isLoading = false;
        }

        Transform FindChildRecursive(Transform parent, string name)
        {
            if (parent.name == name) return parent;
            foreach (Transform child in parent)
            {
                Transform found = FindChildRecursive(child, name);
                if (found != null) return found;
            }
            return null;
        }

        void ApplySelections()
        {
            if (spawnedCharacter == null || blendRenderer == null) return;

            var mats = blendRenderer.sharedMaterials;
            if (bodyMaterials != null && bodyIndex < bodyMaterials.Length) mats[0] = bodyMaterials[bodyIndex];
            if (faceMaterials != null && faceIndex < faceMaterials.Length) mats[1] = faceMaterials[faceIndex];
            blendRenderer.sharedMaterials = mats;

            for (int i = 0; i < instantiatedHats.Count; i++)
                if (instantiatedHats[i] != null) instantiatedHats[i].SetActive(i == hatIndex);

            UpdateHatScale();
            UpdateShoulderWidth();
        }
        #endregion

        #region GUI
        void OnGUI()
        {
            if (isLoading || dataConfig == null) { DrawNoCharacterScreen(); return; }

            EnsureStyles();

            windowScroll = EditorGUILayout.BeginScrollView(windowScroll);
            try
            {

                EditorGUILayout.BeginVertical("box");
                Rect titleRect = EditorGUILayout.GetControlRect(false, 30);
                GUI.Label(titleRect, "CHARACTER CUSTOMIZATION", titleStyle);
                if (iconResetCam != null)
                {
                    const float camIconSize = 22f * 1.3f;
                    Rect camRect = new Rect(titleRect.xMax - camIconSize - 4f, titleRect.y + 4, camIconSize, camIconSize);
                    if (DrawHoverIconButton(iconResetCam, camRect, "Focus / reset camera", "R"))
                        ResetCameraPosition();
                }
                Rect subTitleRect = EditorGUILayout.GetControlRect(false, 16);
                GUI.Label(subTitleRect, "Pick materials, hats and blend shapes", subTitleStyle);
                EditorGUILayout.EndVertical();

                if (spawnedCharacter == null) { DrawNoCharacterScreen(); return; }

                GUILayout.Space(4);
                EditorGUILayout.LabelField("Tip: Lock any section to keep it from changing when you randomize.", helpBoxStyle);
                GUILayout.Space(2);

                DrawBodyColorGrid();
                DrawFaceAndHatRow();

                DrawBlendShapesSection();

                GUILayout.Space(10);
                GUILayout.Label("Character Name", EditorStyles.boldLabel);

                GUIStyle textFieldStyle = new GUIStyle(GUI.skin.textField) { fixedHeight = 25, alignment = TextAnchor.MiddleLeft };
                characterName = EditorGUILayout.TextField(characterName, textFieldStyle);

                GUILayout.Space(10);
                GUILayout.BeginHorizontal();
                float bWidth = (position.width - 24) / 3;

                if (DrawHoverButton("CLEAR", CreateColorStyle("#CC0000"), 40, bWidth))
                {
                    ClearValues();
                    characterName = "";
                }
                GUILayout.Space(4);
                if (DrawHoverButton("RANDOM", CreateColorStyle("#0059FF"), 40, bWidth))
                {
                    RandomizeCharacter();
                    characterName = "Character_" + Random.Range(100, 999);
                }
                GUILayout.Space(4);
                if (DrawHoverButton("SAVE", CreateColorStyle("#00AA55"), 40, bWidth))
                {
                    GeneratePrefab();
                }
                GUILayout.EndHorizontal();
            }
            finally
            {
                EditorGUILayout.EndScrollView();
            }
        }

        private bool DrawHoverButton(string label, GUIStyle style, float h, float w)
        {
            Rect rect = GUILayoutUtility.GetRect(w, h);
            return GUI.Button(rect, label, style);
        }

        void DrawSelector(ref int index, string label, string[] names, System.Action onChange, ref bool isLocked)
        {
            if (names == null || names.Length == 0) return;
            EditorGUILayout.BeginVertical("box");
            Color originalColor = GUI.color;
            if (isLocked) GUI.color = new Color(0.7f, 0.7f, 0.7f, 0.8f);
            GUILayout.Space(4);

            Rect headerRect = EditorGUILayout.GetControlRect(false, 22);
            GUIStyle richLabel = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, richText = true, normal = { textColor = Color.white } };
            GUI.Label(headerRect, $"{label} <color=#A0C3FF>({index + 1}/{names.Length})</color>", richLabel);

            GUI.color = originalColor;
            Rect lockRect = new Rect(headerRect.xMax - 24, headerRect.y, 22, 22);
            if (DrawHoverIconButton(isLocked ? iconLockOff : iconLockOn, lockRect, "Lock / unlock", isLocked ? "U" : "L"))
                isLocked = !isLocked;

            if (isLocked) GUI.color = new Color(0.7f, 0.7f, 0.7f, 0.8f);

            Rect rowRect = EditorGUILayout.GetControlRect(false, 28);
            float arrowW = 28f;
            float labelW = 160f;
            float gap = 8f;
            float totalW = (arrowW * 2f) + labelW + (gap * 2f);
            float startX = rowRect.x + (rowRect.width - totalW) * 0.5f;
            Rect leftRect = new Rect(startX, rowRect.y + 2f, arrowW, rowRect.height - 4f);
            Rect labelRect = new Rect(leftRect.xMax + gap, rowRect.y + 2f, labelW, rowRect.height - 4f);
            Rect rightRect = new Rect(labelRect.xMax + gap, rowRect.y + 2f, arrowW, rowRect.height - 4f);

            if (DrawArrowButton(iconArrowLeft, leftRect, "<") && !isLocked) { index = (index - 1 + names.Length) % names.Length; onChange?.Invoke(); }
            GUI.Label(labelRect, TruncateMiddle(names[index], 18), selectorValueStyle);
            if (DrawArrowButton(iconArrowRight, rightRect, ">") && !isLocked) { index = (index + 1) % names.Length; onChange?.Invoke(); }
            GUI.color = originalColor;
            GUILayout.Space(4);
            EditorGUILayout.EndVertical();
        }

        void DrawBlendShapesSection()
        {
            if (blendRenderer == null || blendValues == null) return;
            GUILayout.Space(10);
            EditorGUILayout.BeginVertical("box");
            Rect hRect = EditorGUILayout.GetControlRect(false, 28);
            GUI.Label(hRect, "BlendShapes", sectionTitleStyle);
            Rect lockRect = new Rect(hRect.xMax - 24, hRect.y + 3, 22, 22);
            if (DrawHoverIconButton(lockBlendShapes ? iconLockOff : iconLockOn, lockRect, "Lock / unlock", lockBlendShapes ? "U" : "L"))
                lockBlendShapes = !lockBlendShapes;

            blendScroll = EditorGUILayout.BeginScrollView(blendScroll, GUILayout.Height(160));
            for (int i = 0; i < blendValues.Length; i++)
            {
                using (new EditorGUI.DisabledScope(lockBlendShapes))
                {
                    EditorGUI.BeginChangeCheck();
                    float val = EditorGUILayout.Slider(blendNames[i], blendValues[i], 0, 100);
                    if (EditorGUI.EndChangeCheck())
                    {
                        blendValues[i] = val;
                        blendRenderer.SetBlendShapeWeight(i, val);
                        UpdateHatScale();
                        UpdateShoulderWidth();
                    }
                }
            }
            EditorGUILayout.EndScrollView();

            GUILayout.Space(6);
            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(lockBlendShapes))
            {
                if (DrawHoverButton("RESET BLENDSHAPES", CreateColorStyle("#CC0000"), 26, 170))
                {
                    for (int i = 0; i < blendValues.Length; i++)
                    {
                        blendValues[i] = 0;
                        blendRenderer.SetBlendShapeWeight(i, 0);
                    }
                    UpdateHatScale();
                    UpdateShoulderWidth();
                }
            }
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }
        #endregion

        #region Helpers & Math
        void DrawFaceAndHatRow()
        {
            string[] faceNames = faceMaterials?.Select(m => m != null ? m.name : "None").ToArray();
            string[] hatNames = hatObjects?.Select(h => h != null ? h.name : "None").ToArray();

            if ((faceNames == null || faceNames.Length == 0) && (hatNames == null || hatNames.Length == 0))
                return;

            EditorGUILayout.BeginHorizontal();

            if (faceNames != null && faceNames.Length > 0)
                DrawPreviewSelector(ref faceIndex, "FACE MATERIAL", faceNames, ref lockFace, true);

            if (hatNames != null && hatNames.Length > 0)
                DrawPreviewSelector(ref hatIndex, "HAT SELECTION", hatNames, ref lockHat, false);

            EditorGUILayout.EndHorizontal();
        }

        void DrawPreviewSelector(ref int index, string label, string[] names, ref bool isLocked, bool isFace)
        {
            index = Mathf.Clamp(index, 0, names.Length - 1);

            EditorGUILayout.BeginVertical("box", GUILayout.ExpandWidth(true));
            Color originalColor = GUI.color;
            if (isLocked) GUI.color = new Color(0.7f, 0.7f, 0.7f, 0.8f);
            GUILayout.Space(4);

            Rect headerRect = EditorGUILayout.GetControlRect(false, 22);
            GUIStyle richLabel = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, richText = true, normal = { textColor = Color.white } };
            richLabel.hover = richLabel.normal;
            richLabel.focused = richLabel.normal;
            richLabel.active = richLabel.normal;
            GUI.Label(headerRect, label, richLabel);

            GUI.color = originalColor;
            Rect lockRect = new Rect(headerRect.xMax - 24, headerRect.y, 22, 22);
            if (DrawHoverIconButton(isLocked ? iconLockOff : iconLockOn, lockRect, "Lock / unlock", isLocked ? "U" : "L"))
                isLocked = !isLocked;

            if (isLocked) GUI.color = new Color(0.7f, 0.7f, 0.7f, 0.8f);

            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            Rect previewRect = GUILayoutUtility.GetRect(96, 96, GUILayout.Width(96), GUILayout.Height(96));
            DrawPreviewTexture(previewRect, index, isFace);
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            GUILayout.Space(4);
            GUIStyle nameStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.85f, 0.85f, 0.85f, 1f) },
                hover = { textColor = new Color(0.85f, 0.85f, 0.85f, 1f) },
                focused = { textColor = new Color(0.85f, 0.85f, 0.85f, 1f) },
                active = { textColor = new Color(0.85f, 0.85f, 0.85f, 1f) }
            };
            GUILayout.Label(TruncateMiddle(names[index], 20), nameStyle);

            GUILayout.Space(4);

            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();

            Rect leftRect = GUILayoutUtility.GetRect(28, 28, GUILayout.Width(28), GUILayout.Height(28));
            if (DrawArrowButton(iconArrowLeft, leftRect, "<") && !isLocked)
            {
                index = (index - 1 + names.Length) % names.Length;
                ApplySelections();
            }

            GUILayout.Space(12);
            GUIStyle countStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 17,
                normal = { textColor = new Color(0.62f, 0.82f, 1f, 1f) },
                hover = { textColor = new Color(0.62f, 0.82f, 1f, 1f) },
                focused = { textColor = new Color(0.62f, 0.82f, 1f, 1f) },
                active = { textColor = new Color(0.62f, 0.82f, 1f, 1f) }
            };
            GUILayout.Label($"{index + 1}/{names.Length}", countStyle, GUILayout.Width(52));
            GUILayout.Space(12);

            Rect rightRect = GUILayoutUtility.GetRect(28, 28, GUILayout.Width(28), GUILayout.Height(28));
            if (DrawArrowButton(iconArrowRight, rightRect, ">") && !isLocked)
            {
                index = (index + 1) % names.Length;
                ApplySelections();
            }

            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            GUI.color = originalColor;
            GUILayout.Space(4);
            EditorGUILayout.EndVertical();
        }

        void DrawPreviewTexture(Rect rect, int index, bool isFace)
        {
            if (isFace)
            {
                EditorGUI.DrawRect(rect, new Color(0.18f, 0.18f, 0.18f, 1f));
                Handles.DrawSolidRectangleWithOutline(rect, Color.clear, new Color(0.75f, 0.9f, 1f, 0.7f));
            }
            else
            {
                Rect top = new Rect(rect.x, rect.y, rect.width, rect.height * 0.55f);
                Rect bottom = new Rect(rect.x, rect.y + top.height, rect.width, rect.height - top.height);
                EditorGUI.DrawRect(top, new Color(0.34f, 0.58f, 0.82f, 1f));
                EditorGUI.DrawRect(bottom, new Color(0.20f, 0.40f, 0.66f, 1f));
                Handles.DrawSolidRectangleWithOutline(rect, Color.clear, new Color(0.75f, 0.9f, 1f, 0.7f));
            }

            Texture preview = isFace ? GetFacePreviewTexture(index) : GetHatPreviewTexture(index);
            if (preview != null)
            {
                Color prev = GUI.color;
                if (!isFace) GUI.color = new Color(1f, 1f, 1f, 0.98f);
                GUI.DrawTexture(rect, preview, ScaleMode.ScaleToFit, true);
                GUI.color = prev;
            }
            else
            {
                GUIStyle fallbackStyle = new GUIStyle(EditorStyles.centeredGreyMiniLabel) { alignment = TextAnchor.MiddleCenter };
                GUI.Label(rect, isFace ? "No Face\nPreview" : "No Hat\nPreview", fallbackStyle);
            }
        }

        Texture GetFacePreviewTexture(int index)
        {
            if (faceMaterials == null || index < 0 || index >= faceMaterials.Length || faceMaterials[index] == null)
                return null;

            Material mat = faceMaterials[index];
            if (mat.HasProperty("_MainTex")) return mat.GetTexture("_MainTex");
            if (mat.HasProperty("_BaseMap")) return mat.GetTexture("_BaseMap");
            return AssetPreview.GetAssetPreview(mat);
        }

        Texture GetHatPreviewTexture(int index)
        {
            if (hatObjects == null || index < 0 || index >= hatObjects.Length || hatObjects[index] == null)
                return null;

            Texture t = AssetPreview.GetAssetPreview(hatObjects[index]);
            if (t == null)
                t = AssetPreview.GetMiniThumbnail(hatObjects[index]);
            return t;
        }

        void DrawBodyColorGrid()
        {
            if (bodyMaterials == null || bodyMaterials.Length == 0) return;

            EditorGUILayout.BeginVertical("box");
            Color originalColor = GUI.color;
            if (lockBody) GUI.color = new Color(0.7f, 0.7f, 0.7f, 0.8f);

            GUILayout.Space(4);
            Rect headerRect = EditorGUILayout.GetControlRect(false, 22);
            GUIStyle richLabel = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, richText = true, normal = { textColor = Color.white } };
            richLabel.hover = richLabel.normal;
            richLabel.focused = richLabel.normal;
            richLabel.active = richLabel.normal;
            GUI.Label(headerRect, "BODY COLOR", richLabel);

            GUI.color = originalColor;
            Rect lockRect = new Rect(headerRect.xMax - 24, headerRect.y, 22, 22);
            if (DrawHoverIconButton(lockBody ? iconLockOff : iconLockOn, lockRect, "Lock / unlock", lockBody ? "U" : "L"))
                lockBody = !lockBody;

            if (lockBody) GUI.color = new Color(0.7f, 0.7f, 0.7f, 0.8f);

            int columns = 12;
            int maxRows = 3;
            float spacing = 4f;
            float cellSize = 22f;
            int maxCells = columns * maxRows;
            int colorCount = Mathf.Min(bodyMaterials.Length, maxCells);
            int rows = Mathf.CeilToInt(colorCount / (float)columns);

            for (int row = 0; row < rows; row++)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                for (int col = 0; col < columns; col++)
                {
                    int i = (col * rows) + row;
                    if (i >= colorCount) break;

                    Rect r = GUILayoutUtility.GetRect(cellSize, cellSize, GUILayout.Width(cellSize), GUILayout.Height(cellSize));
                    Color c = GetMaterialColor(bodyMaterials[i]);
                    EditorGUI.DrawRect(r, c);

                    if (i == bodyIndex)
                    {
                        Handles.DrawSolidRectangleWithOutline(r, Color.clear, Color.white);
                        if (iconCheck != null)
                        {
                            float pad = Mathf.Max(3f, cellSize * 0.18f);
                            Rect iconRect = new Rect(r.x + pad, r.y + pad, r.width - (pad * 2f), r.height - (pad * 2f));
                            GUI.DrawTexture(iconRect, iconCheck, ScaleMode.ScaleToFit, true);
                        }
                    }

                    if (GUI.Button(r, GUIContent.none, GUIStyle.none) && !lockBody)
                    {
                        bodyIndex = i;
                        ApplySelections();
                    }

                    if (col < columns - 1) GUILayout.Space(spacing);
                }
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
                GUILayout.Space(spacing);
            }

            GUI.color = originalColor;
            GUILayout.Space(2);
            EditorGUILayout.EndVertical();
        }

        Color GetMaterialColor(Material mat)
        {
            if (mat == null) return Color.white;
            if (mat.shader != null && mat.shader.name.Contains("Glitter"))
                return mat.HasProperty("_Main_Color") ? mat.GetColor("_Main_Color") : Color.white;
            return mat.HasProperty("_Color") ? mat.color : Color.white;
        }

        bool DrawArrowButton(Texture2D icon, Rect rect, string fallbackText)
        {
            return DrawHoverIconButton(icon, rect, "", fallbackText);
        }

        bool DrawHoverIconButton(Texture2D icon, Rect rect, string tooltip, string fallbackText)
        {
            Color prevColor = GUI.color;
            bool hovered = rect.Contains(Event.current.mousePosition);
            bool mouseDown = hovered && Event.current.type == EventType.MouseDown && Event.current.button == 0;

            GUIContent content = icon != null ? new GUIContent(icon, tooltip) : new GUIContent("", tooltip);
            bool pressed;
            if (icon != null)
            {
                if (hovered)
                    EditorGUI.DrawRect(rect, mouseDown ? new Color(1f, 1f, 1f, 0.20f) : new Color(1f, 1f, 1f, 0.12f));

                pressed = GUI.Button(rect, content, GUIStyle.none);
                GUI.DrawTexture(rect, icon, ScaleMode.ScaleToFit, true);
            }
            else
            {
                pressed = GUI.Button(rect, fallbackText, flatMiniButtonStyle);
            }

            GUI.color = prevColor;
            return pressed;
        }

        GUIStyle CreateColorStyle(string baseHex)
        {
            Color c; ColorUtility.TryParseHtmlString(baseHex, out c);
            Color hover = new Color(
                Mathf.Clamp01(c.r + 0.08f),
                Mathf.Clamp01(c.g + 0.08f),
                Mathf.Clamp01(c.b + 0.08f),
                c.a);
            Color active = new Color(
                Mathf.Clamp01(c.r - 0.08f),
                Mathf.Clamp01(c.g - 0.08f),
                Mathf.Clamp01(c.b - 0.08f),
                c.a);

            GUIStyle s = new GUIStyle(GUI.skin.button) { normal = { textColor = Color.white }, fontStyle = FontStyle.Bold };
            Texture2D t = new Texture2D(1, 1); t.SetPixel(0, 0, c); t.Apply();
            Texture2D th = new Texture2D(1, 1); th.SetPixel(0, 0, hover); th.Apply();
            Texture2D ta = new Texture2D(1, 1); ta.SetPixel(0, 0, active); ta.Apply();
            s.normal.background = t;
            s.hover.background = th;
            s.active.background = ta;
            s.focused.background = th;
            return s;
        }

        Texture2D LoadIcon(string resourcePath, params string[] editorIconNames)
        {
            var tex = Resources.Load<Texture2D>(resourcePath);
            if (tex != null) return tex;

            for (int i = 0; i < editorIconNames.Length; i++)
            {
                var content = EditorGUIUtility.IconContent(editorIconNames[i]);
                if (content != null && content.image != null)
                    return content.image as Texture2D;
            }
            return null;
        }

        string TruncateMiddle(string value, int maxChars)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maxChars) return value;
            int keep = Mathf.Max(2, (maxChars - 3) / 2);
            return value.Substring(0, keep) + "..." + value.Substring(value.Length - keep);
        }

        void FocusCameraOnCharacter()
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || spawnedCharacter == null) return;
            originalCamPos = sceneView.pivot;
            originalCamRot = sceneView.rotation;
            sceneView.LookAt(spawnedCharacter.transform.position + new Vector3(0, 1.2f, 0), Quaternion.Euler(20f, -145f, 0f), 2.3f);
            sceneView.orthographic = true;
            cameraChanged = true;
        }

        void ResetCameraPosition()
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null) return;
            if (cameraChanged) { sceneView.LookAt(originalCamPos, originalCamRot, sceneView.size); sceneView.orthographic = false; cameraChanged = false; }
            else FocusCameraOnCharacter();
        }

        void LoadIcons()
        {
            iconLockOn = LoadIcon("Icons/lock_on", "LockIcon-On", "LockIcon");
            iconLockOff = LoadIcon("Icons/lock_off", "LockIcon");
            iconArrowLeft = LoadIcon("Icons/arrow_left", "tab_prev", "ArrowNavigationLeft");
            iconArrowRight = LoadIcon("Icons/arrow_right", "tab_next", "ArrowNavigationRight");
            iconResetCam = LoadIcon("Icons/reset_cam", "SceneViewCamera", "d_SceneViewCamera");
            iconCheck = LoadIcon("Icons/CheckIcon", "TestPassed");
        }

        void ClearValues()
        {
            bodyIndex = faceIndex = hatIndex = 0;
            if (blendValues != null)
                for (int i = 0; i < blendValues.Length; i++) { blendValues[i] = 0; blendRenderer.SetBlendShapeWeight(i, 0); }
            ApplySelections();
        }

        void RandomizeCharacter()
        {
            if (bodyMaterials != null && !lockBody) bodyIndex = Random.Range(0, bodyMaterials.Length);
            if (faceMaterials != null && !lockFace) faceIndex = Random.Range(0, faceMaterials.Length);
            if (instantiatedHats != null && instantiatedHats.Count > 0 && !lockHat) hatIndex = Random.Range(0, instantiatedHats.Count);
            if (!lockBlendShapes && blendValues != null)
                for (int i = 0; i < blendValues.Length; i++) { float r = Random.Range(0f, 100f); blendValues[i] = r; blendRenderer.SetBlendShapeWeight(i, r); }
            ApplySelections();
        }

        void GeneratePrefab()
        {
            string path = "Assets/Pack_PartyCharacters/Prefabs/";
            if (!System.IO.Directory.Exists(path)) System.IO.Directory.CreateDirectory(path);
            string finalName = string.IsNullOrEmpty(characterName) ? "character_" + (System.IO.Directory.GetFiles(path, "*.prefab").Length + 1) : characterName.Trim();
            string fullPath = $"{path}{finalName}.prefab";
            var saved = PrefabUtility.SaveAsPrefabAssetAndConnect(spawnedCharacter, fullPath, InteractionMode.AutomatedAction);
            if (saved != null)
                Debug.Log($"[CharacterCustomizer] Save başarılı. Konum: {fullPath}");
            else
                Debug.LogWarning("[CharacterCustomizer] Save başarısız oldu.");
        }

        void UpdateHatScale()
        {
            if (blendRenderer == null || instantiatedHats == null || hatIndex >= instantiatedHats.Count) return;

            float top = 0, fat = 0;
            for (int i = 0; i < blendRenderer.sharedMesh.blendShapeCount; i++)
            {
                string n = blendRenderer.sharedMesh.GetBlendShapeName(i).ToLower();
                if (n.Contains("top")) top = blendRenderer.GetBlendShapeWeight(i);
                if (n.Contains("fat")) fat = blendRenderer.GetBlendShapeWeight(i);
            }

            var smr = instantiatedHats[hatIndex].GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr)
            {
                for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++)
                {
                    if (smr.sharedMesh.GetBlendShapeName(i).IndexOf("scale", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        smr.SetBlendShapeWeight(i, (top + fat) / 2f);
                    }
                }
            }
        }

        void UpdateShoulderWidth()
        {
            if (spawnedCharacter == null || blendRenderer == null) return;

            float fatWeight = 0;
            float topWeight = 0;
            float midWeight = 0;
            float bottomWeight = 0;

            for (int i = 0; i < blendRenderer.sharedMesh.blendShapeCount; i++)
            {
                string n = blendRenderer.sharedMesh.GetBlendShapeName(i);

                if (n.IndexOf("Fat", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    fatWeight = blendRenderer.GetBlendShapeWeight(i);

                else if (n.IndexOf("Top", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    topWeight = blendRenderer.GetBlendShapeWeight(i);

                else if (n.IndexOf("Mid", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    midWeight = blendRenderer.GetBlendShapeWeight(i);

                else if (n.IndexOf("Bottom", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    bottomWeight = blendRenderer.GetBlendShapeWeight(i);
            }

            Transform leftS = FindChildRecursive(spawnedCharacter.transform, "LeftShoulder");
            Transform rightS = FindChildRecursive(spawnedCharacter.transform, "RightShoulder");

            if (leftS && rightS)
            {
                float shoulderOffsetValue = 0.02f;

                float totalWidthImpact = (fatWeight + (topWeight * 0.5f) + (midWeight * 0.6f) + (bottomWeight * 0.5f)) * 10f;

                float baseLX = -0.45f;
                float baseRX = 0.45f;

                leftS.localPosition = new Vector3(baseLX - (totalWidthImpact * shoulderOffsetValue), leftS.localPosition.y, leftS.localPosition.z);
                rightS.localPosition = new Vector3(baseRX + (totalWidthImpact * shoulderOffsetValue), rightS.localPosition.y, rightS.localPosition.z);
            }
        }

        void DrawNoCharacterScreen() { if (GUILayout.Button("SPAWN FROM SO", GUILayout.Height(40))) InitializeWindow(); }

        void CleanupSpawnedCharacter()
        {
            if (spawnedCharacter != null)
            {
                DestroyImmediate(spawnedCharacter);
                spawnedCharacter = null;
            }

            var existing = GameObject.Find("Character_Customize");
            if (existing != null)
                DestroyImmediate(existing);
        }
        #endregion
    }
}
