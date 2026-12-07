using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Editor tool: deep-copies every component value and nested GameObject
/// from a source hierarchy (e.g. BOT_Prefab) onto a target hierarchy
/// (e.g. BOT) that already exists in the scene, and can verify afterwards
/// that the two hierarchies are an exact match.
///
/// Menu: Tools > BOT Sync > Open Window
/// </summary>
public class BotSyncWindow : EditorWindow
{
    private GameObject sourceRoot; // e.g. BOT_Prefab
    private GameObject targetRoot; // e.g. BOT (in scene hierarchy)

    private bool addMissingChildren = true;
    private bool removeExtras = false;   // sync: if true, target becomes an EXACT mirror
    private bool verifyStrict = true;    // verify: flag extras present on target but not source

    private Vector2 scrollPos;
    private readonly List<DiffEntry> lastReport = new List<DiffEntry>();
    private int checkedObjectCount = 0;
    private bool hasRunVerify = false;

    // Built during sync: maps every source GameObject/Component to its
    // corresponding target GameObject/Component. Used afterwards to
    // remap reference fields that still point into the source hierarchy.
    private readonly Dictionary<UnityEngine.Object, UnityEngine.Object> objectMap =
        new Dictionary<UnityEngine.Object, UnityEngine.Object>();

    // Built fresh every time Verify runs (read-only structural matching,
    // independent of whether a sync has ever happened). Used to know what
    // a source reference SHOULD map to on the target when comparing.
    private readonly Dictionary<UnityEngine.Object, UnityEngine.Object> verifyMap =
        new Dictionary<UnityEngine.Object, UnityEngine.Object>();

    private enum DiffKind { Mismatch, Warning }

    private struct DiffEntry
    {
        public string path;
        public string message;
        public DiffKind kind;
        public DiffEntry(string path, string message, DiffKind kind)
        {
            this.path = path;
            this.message = message;
            this.kind = kind;
        }
    }

    [MenuItem("Tools/BOT Sync/Open Window")]
    public static void ShowWindow()
    {
        var window = GetWindow<BotSyncWindow>("BOT Sync");
        window.minSize = new Vector2(380, 300);
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("BOT Property Sync Tool", EditorStyles.boldLabel);
        EditorGUILayout.Space();

        sourceRoot = (GameObject)EditorGUILayout.ObjectField(
            new GUIContent("Source (BOT_Prefab)", "The prefab asset or object to copy FROM"),
            sourceRoot, typeof(GameObject), true);

        targetRoot = (GameObject)EditorGUILayout.ObjectField(
            new GUIContent("Target (BOT)", "The scene hierarchy object to copy TO"),
            targetRoot, typeof(GameObject), true);

        EditorGUILayout.Space();
        addMissingChildren = EditorGUILayout.ToggleLeft(
            new GUIContent("Add missing child GameObjects", "Clone any child that exists in Source but not in Target"),
            addMissingChildren);

        removeExtras = EditorGUILayout.ToggleLeft(
            new GUIContent("Sync: remove extras (exact mirror)", "Delete components/children on Target that don't exist on Source during copy. Off = non-destructive."),
            removeExtras);

        verifyStrict = EditorGUILayout.ToggleLeft(
            new GUIContent("Verify: flag extra components/children", "When checking, also flag things present on Target but not on Source"),
            verifyStrict);

        EditorGUILayout.Space();

        using (new EditorGUI.DisabledScope(sourceRoot == null || targetRoot == null || sourceRoot == targetRoot))
        {
            EditorGUILayout.BeginHorizontal();

            if (GUILayout.Button("Copy All Properties", GUILayout.Height(30)))
            {
                if (EditorUtility.DisplayDialog(
                        "Confirm Sync",
                        $"This will overwrite properties on '{targetRoot.name}' with values from '{sourceRoot.name}'.\n\n" +
                        (removeExtras ? "Extra components/children on the target WILL be deleted." : "Extra components/children on the target will be left alone.") +
                        "\n\nThis is undoable (Ctrl+Z).",
                        "Sync", "Cancel"))
                {
                    RunSync();
                    RunVerify();
                }
            }

            if (GUILayout.Button("Verify Only", GUILayout.Height(30)))
            {
                RunVerify();
            }

            EditorGUILayout.EndHorizontal();
        }

        if (sourceRoot != null && sourceRoot == targetRoot)
        {
            EditorGUILayout.HelpBox("Source and Target cannot be the same object.", MessageType.Warning);
        }

        DrawReport();
    }

    // ---------------------------------------------------------------
    // Report UI
    // ---------------------------------------------------------------

    private void DrawReport()
    {
        if (!hasRunVerify) return;

        EditorGUILayout.Space();

        int mismatchCount = lastReport.Count(d => d.kind == DiffKind.Mismatch);
        int warningCount = lastReport.Count(d => d.kind == DiffKind.Warning);

        if (mismatchCount == 0 && warningCount == 0)
        {
            EditorGUILayout.HelpBox(
                $"Exact match — {checkedObjectCount} GameObject(s) checked, no differences found.",
                MessageType.Info);
        }
        else
        {
            EditorGUILayout.HelpBox(
                $"{checkedObjectCount} GameObject(s) checked — {mismatchCount} mismatch(es), {warningCount} warning(s).",
                mismatchCount > 0 ? MessageType.Error : MessageType.Warning);
        }

        if (lastReport.Count == 0) return;

        scrollPos = EditorGUILayout.BeginScrollView(scrollPos, GUILayout.Height(220));
        Color prevColor = GUI.color;

        foreach (var entry in lastReport)
        {
            GUI.color = entry.kind == DiffKind.Mismatch
                ? new Color(1f, 0.55f, 0.55f)
                : new Color(1f, 0.85f, 0.4f);

            string icon = entry.kind == DiffKind.Mismatch ? "\u2716" : "\u26A0";
            EditorGUILayout.LabelField($"{icon} {entry.path}: {entry.message}", EditorStyles.wordWrappedLabel);
        }

        GUI.color = prevColor;
        EditorGUILayout.EndScrollView();
    }

    // ---------------------------------------------------------------
    // Sync entry point
    // ---------------------------------------------------------------

    private void RunSync()
    {
        Undo.SetCurrentGroupName("BOT Sync");
        int undoGroup = Undo.GetCurrentGroup();

        try
        {
            objectMap.Clear();

            var options = new SyncOptions
            {
                addMissingChildren = addMissingChildren,
                removeExtras = removeExtras
            };

            SyncGameObject(sourceRoot, targetRoot, options);

            int remapped = RemapReferences();

            EditorUtility.SetDirty(targetRoot);
            if (!Application.isPlaying)
                EditorSceneManager.MarkSceneDirty(targetRoot.scene);

            Debug.Log($"[BOT Sync] Copy completed: '{sourceRoot.name}' -> '{targetRoot.name}' ({remapped} internal reference(s) remapped)");
        }
        finally
        {
            Undo.CollapseUndoOperations(undoGroup);
        }
    }

    private struct SyncOptions
    {
        public bool addMissingChildren;
        public bool removeExtras;
    }

    // ---------------------------------------------------------------
    // Core recursive sync (mutates target)
    // ---------------------------------------------------------------

    private void SyncGameObject(GameObject source, GameObject target, SyncOptions opts)
    {
        objectMap[source] = target;

        Undo.RecordObject(target, "Sync GameObject");

        target.tag = source.tag;
        GameObjectUtility.SetStaticEditorFlags(target, GameObjectUtility.GetStaticEditorFlags(source));
        target.layer = source.layer;
        target.SetActive(source.activeSelf);

        SyncComponents(source, target, opts);
        SyncChildren(source, target, opts);
    }

    private void SyncComponents(GameObject source, GameObject target, SyncOptions opts)
    {
        Component[] sourceComponents = source.GetComponents<Component>();
        List<Component> targetComponents = new List<Component>(target.GetComponents<Component>());
        bool[] consumed = new bool[targetComponents.Count];

        foreach (Component srcComp in sourceComponents)
        {
            if (srcComp == null) continue;
            Type type = srcComp.GetType();

            int matchIndex = -1;
            for (int i = 0; i < targetComponents.Count; i++)
            {
                if (consumed[i]) continue;
                if (targetComponents[i] != null && targetComponents[i].GetType() == type)
                {
                    matchIndex = i;
                    break;
                }
            }

            Component targetComp;
            if (matchIndex >= 0)
            {
                targetComp = targetComponents[matchIndex];
                consumed[matchIndex] = true;
            }
            else
            {
                targetComp = Undo.AddComponent(target, type);
            }

            objectMap[srcComp] = targetComp;
            CopyComponentValues(srcComp, targetComp);
        }

        if (opts.removeExtras)
        {
            for (int i = 0; i < targetComponents.Count; i++)
            {
                if (consumed[i]) continue;
                Component extra = targetComponents[i];
                if (extra == null || extra is Transform) continue;
                Undo.DestroyObjectImmediate(extra);
            }
        }
    }

    private static void CopyComponentValues(Component source, Component target)
    {
        if (source is RectTransform srcRect && target is RectTransform tgtRect)
        {
            Undo.RecordObject(tgtRect, "Copy RectTransform");
            tgtRect.localPosition = srcRect.localPosition;
            tgtRect.localRotation = srcRect.localRotation;
            tgtRect.localScale = srcRect.localScale;
            tgtRect.anchorMin = srcRect.anchorMin;
            tgtRect.anchorMax = srcRect.anchorMax;
            tgtRect.anchoredPosition = srcRect.anchoredPosition;
            tgtRect.anchoredPosition3D = srcRect.anchoredPosition3D;
            tgtRect.sizeDelta = srcRect.sizeDelta;
            tgtRect.pivot = srcRect.pivot;
            return;
        }

        if (source is Transform srcT && target is Transform tgtT)
        {
            Undo.RecordObject(tgtT, "Copy Transform");
            tgtT.localPosition = srcT.localPosition;
            tgtT.localRotation = srcT.localRotation;
            tgtT.localScale = srcT.localScale;
            return;
        }

        Undo.RecordObject(target, "Copy Component Values");
        EditorUtility.CopySerialized(source, target);
    }

    private void SyncChildren(GameObject source, GameObject target, SyncOptions opts)
    {
        int sourceChildCount = source.transform.childCount;

        Dictionary<string, Queue<Transform>> targetByName = new Dictionary<string, Queue<Transform>>();
        Transform[] targetChildrenSnapshot = new Transform[target.transform.childCount];
        for (int i = 0; i < target.transform.childCount; i++)
        {
            Transform t = target.transform.GetChild(i);
            targetChildrenSnapshot[i] = t;
            if (!targetByName.TryGetValue(t.name, out Queue<Transform> q))
            {
                q = new Queue<Transform>();
                targetByName[t.name] = q;
            }
            q.Enqueue(t);
        }

        HashSet<Transform> matched = new HashSet<Transform>();

        for (int i = 0; i < sourceChildCount; i++)
        {
            Transform srcChild = source.transform.GetChild(i);
            Transform tgtChild = null;

            if (targetByName.TryGetValue(srcChild.name, out Queue<Transform> q) && q.Count > 0)
            {
                tgtChild = q.Dequeue();
            }

            if (tgtChild == null)
            {
                if (!opts.addMissingChildren) continue;

                GameObject clone = Instantiate(srcChild.gameObject);
                clone.name = srcChild.name;
                Undo.RegisterCreatedObjectUndo(clone, "Create Missing Child");
                clone.transform.SetParent(target.transform, false);
                clone.transform.SetSiblingIndex(i);
                matched.Add(clone.transform);
                MapClonedHierarchy(srcChild.gameObject, clone);
                continue;
            }

            matched.Add(tgtChild);
            tgtChild.SetSiblingIndex(i);
            SyncGameObject(srcChild.gameObject, tgtChild.gameObject, opts);
        }

        if (opts.removeExtras)
        {
            foreach (Transform t in targetChildrenSnapshot)
            {
                if (t != null && !matched.Contains(t))
                {
                    Undo.DestroyObjectImmediate(t.gameObject);
                }
            }
        }
    }

    /// <summary>
    /// A freshly-cloned missing child is already an exact structural copy of
    /// its source, so we don't need to run the full sync on it — but we do
    /// still need to record source->clone pairs so references pointing at
    /// this subtree can be remapped in the pass below.
    /// </summary>
    private void MapClonedHierarchy(GameObject source, GameObject clone)
    {
        Transform[] srcTransforms = source.GetComponentsInChildren<Transform>(true);
        Transform[] cloneTransforms = clone.GetComponentsInChildren<Transform>(true);
        int count = Mathf.Min(srcTransforms.Length, cloneTransforms.Length);

        for (int i = 0; i < count; i++)
        {
            GameObject srcGO = srcTransforms[i].gameObject;
            GameObject cloneGO = cloneTransforms[i].gameObject;
            objectMap[srcGO] = cloneGO;

            Component[] srcComps = srcGO.GetComponents<Component>();
            Component[] cloneComps = cloneGO.GetComponents<Component>();
            int compCount = Mathf.Min(srcComps.Length, cloneComps.Length);

            for (int j = 0; j < compCount; j++)
            {
                if (srcComps[j] != null && cloneComps[j] != null)
                    objectMap[srcComps[j]] = cloneComps[j];
            }
        }
    }

    /// <summary>
    /// Final pass after the copy: any reference field on the target that
    /// still points at an object inside the source hierarchy gets rewritten
    /// to point at the corresponding object on the target, using the map
    /// built while syncing. No components are added or removed here -
    /// existing fields are simply repointed.
    /// </summary>
    private int RemapReferences()
    {
        int remappedCount = 0;
        Component[] allTargetComponents = targetRoot.GetComponentsInChildren<Component>(true);

        foreach (Component comp in allTargetComponents)
        {
            if (comp == null || comp is Transform) continue;

            SerializedObject so = new SerializedObject(comp);
            SerializedProperty sp = so.GetIterator();
            bool modifiedAny = false;

            while (sp.NextVisible(true))
            {
                if (sp.propertyType != SerializedPropertyType.ObjectReference) continue;
                if (sp.propertyPath == "m_Script") continue;

                UnityEngine.Object current = sp.objectReferenceValue;
                if (current == null) continue;

                if (objectMap.TryGetValue(current, out UnityEngine.Object mapped))
                {
                    if (!modifiedAny)
                    {
                        Undo.RecordObject(comp, "Remap Internal References");
                        modifiedAny = true;
                    }
                    sp.objectReferenceValue = mapped;
                    remappedCount++;
                }
            }

            if (modifiedAny)
            {
                so.ApplyModifiedProperties();
            }
        }

        return remappedCount;
    }

    // ---------------------------------------------------------------
    // Verify entry point (read-only, builds a report)
    // ---------------------------------------------------------------

    private void RunVerify()
    {
        lastReport.Clear();
        checkedObjectCount = 0;

        if (sourceRoot == null || targetRoot == null)
        {
            hasRunVerify = false;
            return;
        }

        verifyMap.Clear();
        BuildCorrespondenceMap(sourceRoot, targetRoot);

        VerifyGameObject(sourceRoot, targetRoot, sourceRoot.name);
        hasRunVerify = true;
    }

    /// <summary>
    /// Read-only pass that figures out, purely from current structure (name
    /// matching for children, type matching for components), which source
    /// object corresponds to which target object. Doesn't create or change
    /// anything - safe to call even if a sync was never run.
    /// </summary>
    private void BuildCorrespondenceMap(GameObject source, GameObject target)
    {
        verifyMap[source] = target;

        Component[] sourceComponents = source.GetComponents<Component>();
        List<Component> targetComponents = new List<Component>(target.GetComponents<Component>());
        bool[] consumed = new bool[targetComponents.Count];

        foreach (Component srcComp in sourceComponents)
        {
            if (srcComp == null) continue;
            Type type = srcComp.GetType();

            int matchIndex = -1;
            for (int i = 0; i < targetComponents.Count; i++)
            {
                if (consumed[i]) continue;
                if (targetComponents[i] != null && targetComponents[i].GetType() == type)
                {
                    matchIndex = i;
                    break;
                }
            }

            if (matchIndex >= 0)
            {
                verifyMap[srcComp] = targetComponents[matchIndex];
                consumed[matchIndex] = true;
            }
        }

        Dictionary<string, Queue<Transform>> targetByName = new Dictionary<string, Queue<Transform>>();
        for (int i = 0; i < target.transform.childCount; i++)
        {
            Transform t = target.transform.GetChild(i);
            if (!targetByName.TryGetValue(t.name, out Queue<Transform> q))
            {
                q = new Queue<Transform>();
                targetByName[t.name] = q;
            }
            q.Enqueue(t);
        }

        for (int i = 0; i < source.transform.childCount; i++)
        {
            Transform srcChild = source.transform.GetChild(i);
            if (targetByName.TryGetValue(srcChild.name, out Queue<Transform> q) && q.Count > 0)
            {
                Transform tgtChild = q.Dequeue();
                BuildCorrespondenceMap(srcChild.gameObject, tgtChild.gameObject);
            }
        }
    }

    private void VerifyGameObject(GameObject source, GameObject target, string path)
    {
        checkedObjectCount++;

        if (source.tag != target.tag)
            lastReport.Add(new DiffEntry(path, $"tag: '{source.tag}' vs '{target.tag}'", DiffKind.Mismatch));

        if (source.layer != target.layer)
            lastReport.Add(new DiffEntry(path, $"layer: {source.layer} vs {target.layer}", DiffKind.Mismatch));

        if (GameObjectUtility.GetStaticEditorFlags(source) != GameObjectUtility.GetStaticEditorFlags(target))
            lastReport.Add(new DiffEntry(path, "static flags differ", DiffKind.Mismatch));

        if (source.activeSelf != target.activeSelf)
            lastReport.Add(new DiffEntry(path, $"activeSelf: {source.activeSelf} vs {target.activeSelf}", DiffKind.Mismatch));

        VerifyComponents(source, target, path);
        VerifyChildren(source, target, path);
    }

    private void VerifyComponents(GameObject source, GameObject target, string path)
    {
        Component[] sourceComponents = source.GetComponents<Component>();
        List<Component> targetComponents = new List<Component>(target.GetComponents<Component>());
        bool[] consumed = new bool[targetComponents.Count];

        foreach (Component srcComp in sourceComponents)
        {
            if (srcComp == null) continue;
            Type type = srcComp.GetType();

            int matchIndex = -1;
            for (int i = 0; i < targetComponents.Count; i++)
            {
                if (consumed[i]) continue;
                if (targetComponents[i] != null && targetComponents[i].GetType() == type)
                {
                    matchIndex = i;
                    break;
                }
            }

            if (matchIndex < 0)
            {
                lastReport.Add(new DiffEntry(path, $"missing component [{type.Name}]", DiffKind.Mismatch));
                continue;
            }

            consumed[matchIndex] = true;
            CompareComponents(srcComp, targetComponents[matchIndex], path);
        }

        if (verifyStrict)
        {
            for (int i = 0; i < targetComponents.Count; i++)
            {
                if (consumed[i]) continue;
                Component extra = targetComponents[i];
                if (extra == null || extra is Transform) continue;
                lastReport.Add(new DiffEntry(path, $"extra component [{extra.GetType().Name}] not present in source", DiffKind.Mismatch));
            }
        }
    }

    private void VerifyChildren(GameObject source, GameObject target, string path)
    {
        Dictionary<string, Queue<Transform>> targetByName = new Dictionary<string, Queue<Transform>>();
        for (int i = 0; i < target.transform.childCount; i++)
        {
            Transform t = target.transform.GetChild(i);
            if (!targetByName.TryGetValue(t.name, out Queue<Transform> q))
            {
                q = new Queue<Transform>();
                targetByName[t.name] = q;
            }
            q.Enqueue(t);
        }

        HashSet<Transform> matchedTargets = new HashSet<Transform>();

        for (int i = 0; i < source.transform.childCount; i++)
        {
            Transform srcChild = source.transform.GetChild(i);
            string childPath = path + "/" + srcChild.name;

            if (targetByName.TryGetValue(srcChild.name, out Queue<Transform> q) && q.Count > 0)
            {
                Transform tgtChild = q.Dequeue();
                matchedTargets.Add(tgtChild);
                VerifyGameObject(srcChild.gameObject, tgtChild.gameObject, childPath);
            }
            else
            {
                lastReport.Add(new DiffEntry(childPath, "missing on target", DiffKind.Mismatch));
            }
        }

        if (verifyStrict)
        {
            for (int i = 0; i < target.transform.childCount; i++)
            {
                Transform t = target.transform.GetChild(i);
                if (!matchedTargets.Contains(t))
                {
                    lastReport.Add(new DiffEntry(path + "/" + t.name, "extra child not present in source", DiffKind.Mismatch));
                }
            }
        }
    }

    private void CompareComponents(Component source, Component target, string path)
    {
        string label = $"{path} [{source.GetType().Name}]";

        if (source.GetType() != target.GetType())
        {
            lastReport.Add(new DiffEntry(path, $"component type mismatch: {source.GetType().Name} vs {target.GetType().Name}", DiffKind.Mismatch));
            return;
        }

        if (source is RectTransform srt && target is RectTransform trt)
        {
            if (!Approx(srt.localPosition, trt.localPosition)) lastReport.Add(new DiffEntry(label, "localPosition differs", DiffKind.Mismatch));
            if (!Approx(srt.localRotation, trt.localRotation)) lastReport.Add(new DiffEntry(label, "localRotation differs", DiffKind.Mismatch));
            if (!Approx(srt.localScale, trt.localScale)) lastReport.Add(new DiffEntry(label, "localScale differs", DiffKind.Mismatch));
            if (!Approx(srt.anchorMin, trt.anchorMin)) lastReport.Add(new DiffEntry(label, "anchorMin differs", DiffKind.Mismatch));
            if (!Approx(srt.anchorMax, trt.anchorMax)) lastReport.Add(new DiffEntry(label, "anchorMax differs", DiffKind.Mismatch));
            if (!Approx(srt.anchoredPosition, trt.anchoredPosition)) lastReport.Add(new DiffEntry(label, "anchoredPosition differs", DiffKind.Mismatch));
            if (!Approx(srt.sizeDelta, trt.sizeDelta)) lastReport.Add(new DiffEntry(label, "sizeDelta differs", DiffKind.Mismatch));
            if (!Approx(srt.pivot, trt.pivot)) lastReport.Add(new DiffEntry(label, "pivot differs", DiffKind.Mismatch));
            return;
        }

        if (source is Transform st && target is Transform tt)
        {
            if (!Approx(st.localPosition, tt.localPosition)) lastReport.Add(new DiffEntry(label, "localPosition differs", DiffKind.Mismatch));
            if (!Approx(st.localRotation, tt.localRotation)) lastReport.Add(new DiffEntry(label, "localRotation differs", DiffKind.Mismatch));
            if (!Approx(st.localScale, tt.localScale)) lastReport.Add(new DiffEntry(label, "localScale differs", DiffKind.Mismatch));
            return;
        }

        SerializedObject soSource = new SerializedObject(source);
        SerializedObject soTarget = new SerializedObject(target);
        SerializedProperty spSource = soSource.GetIterator();
        SerializedProperty spTarget = soTarget.GetIterator();

        bool enter = true;
        while (spSource.NextVisible(enter) && spTarget.NextVisible(enter))
        {
            enter = true;

            if (spSource.propertyPath != spTarget.propertyPath)
            {
                lastReport.Add(new DiffEntry(label, $"structure differs near '{spSource.propertyPath}'", DiffKind.Mismatch));
                break;
            }

            if (spSource.propertyPath == "m_Script") continue;

            if (spSource.propertyType == SerializedPropertyType.ObjectReference)
            {
                UnityEngine.Object a = spSource.objectReferenceValue;
                UnityEngine.Object b = spTarget.objectReferenceValue;

                if (a == null)
                {
                    if (b != null)
                        lastReport.Add(new DiffEntry(label, $"{spSource.propertyPath} differs", DiffKind.Mismatch));
                    continue;
                }

                if (ReferencesInsideSourceHierarchy(a))
                {
                    // Internal reference: it SHOULD point at the corresponding
                    // target object, not at the literal source object.
                    if (verifyMap.TryGetValue(a, out UnityEngine.Object expected) && b == expected)
                    {
                        // correctly remapped - no diff
                    }
                    else if (b == a)
                    {
                        lastReport.Add(new DiffEntry(label, $"{spSource.propertyPath} still points into source hierarchy (not remapped)", DiffKind.Warning));
                    }
                    else
                    {
                        lastReport.Add(new DiffEntry(label, $"{spSource.propertyPath} differs", DiffKind.Mismatch));
                    }
                }
                else if (a != b)
                {
                    // External reference (asset, scene-wide manager, etc.) - should match exactly.
                    lastReport.Add(new DiffEntry(label, $"{spSource.propertyPath} differs", DiffKind.Mismatch));
                }

                continue;
            }

            if (!ValuesEqual(spSource, spTarget))
            {
                lastReport.Add(new DiffEntry(label, $"{spSource.propertyPath} differs", DiffKind.Mismatch));
            }
        }
    }

    private bool ReferencesInsideSourceHierarchy(UnityEngine.Object objRef)
    {
        if (objRef == null || sourceRoot == null) return false;

        Transform t = objRef is GameObject go ? go.transform : (objRef as Component)?.transform;
        if (t == null) return false;

        Transform cur = t;
        while (cur != null)
        {
            if (cur == sourceRoot.transform) return true;
            cur = cur.parent;
        }
        return false;
    }

    private static bool ValuesEqual(SerializedProperty a, SerializedProperty b)
    {
        switch (a.propertyType)
        {
            case SerializedPropertyType.Integer: return a.intValue == b.intValue;
            case SerializedPropertyType.Boolean: return a.boolValue == b.boolValue;
            case SerializedPropertyType.Float: return Mathf.Approximately(a.floatValue, b.floatValue);
            case SerializedPropertyType.String: return a.stringValue == b.stringValue;
            case SerializedPropertyType.Color: return a.colorValue == b.colorValue;
            case SerializedPropertyType.LayerMask: return a.intValue == b.intValue;
            case SerializedPropertyType.Enum: return a.enumValueIndex == b.enumValueIndex;
            case SerializedPropertyType.Vector2: return Approx(a.vector2Value, b.vector2Value);
            case SerializedPropertyType.Vector3: return Approx(a.vector3Value, b.vector3Value);
            case SerializedPropertyType.Vector4: return a.vector4Value == b.vector4Value;
            case SerializedPropertyType.Rect: return a.rectValue == b.rectValue;
            case SerializedPropertyType.ArraySize: return a.intValue == b.intValue;
            case SerializedPropertyType.Character: return a.intValue == b.intValue;
            case SerializedPropertyType.Bounds: return a.boundsValue == b.boundsValue;
            case SerializedPropertyType.Quaternion: return Approx(a.quaternionValue, b.quaternionValue);
            case SerializedPropertyType.Vector2Int: return a.vector2IntValue == b.vector2IntValue;
            case SerializedPropertyType.Vector3Int: return a.vector3IntValue == b.vector3IntValue;
            case SerializedPropertyType.AnimationCurve:
                return a.animationCurveValue != null && b.animationCurveValue != null &&
                       a.animationCurveValue.keys.Length == b.animationCurveValue.keys.Length;
            default:
                // Generic/managed-reference containers are walked via their own child
                // properties by the iterator, so there's nothing to compare directly here.
                return true;
        }
    }

    private static bool Approx(Vector3 a, Vector3 b, float eps = 0.0001f) => (a - b).sqrMagnitude < eps * eps;
    private static bool Approx(Vector2 a, Vector2 b, float eps = 0.0001f) => (a - b).sqrMagnitude < eps * eps;
    private static bool Approx(Quaternion a, Quaternion b) => Quaternion.Angle(a, b) < 0.05f;
}