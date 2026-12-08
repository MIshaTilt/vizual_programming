using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace CrowdCity.Editor
{
    public static class CrowdCityAssetSetup
    {
        public const string StickmanFbxPath = "Assets/PolyOne/Free Stickman/Model/Free Pack - Stick Man.fbx";
        public const string AnimFolder = "Assets/PolyOne/Free Stickman/Animation";
        public const string ShaderGraphPath = "Assets/Shaders/CrowdCitizenSkinning.shadergraph";
        public const string MaterialPath = "Assets/Materials/CrowdCitizenMat.mat";
        public const string PrefabPath = "Assets/Prefabs/CrowdCitizenPrefab.prefab";
        public const string PrefabCPPath = "Assets/Prefabs/CrowdCitizen_CP.prefab";
        public const string PrefabSIPath = "Assets/Prefabs/CrowdCitizen_SI.prefab";
        public const string PrefabBurberryPath = "Assets/Prefabs/CrowdCitizen_Burberry.prefab";

        [MenuItem("Tools/Crowd City/Setup Character, Shader & Prefab")]
        public static GameObject SetupAllAssets()
        {
            EnsureFolder("Assets/Shaders");
            EnsureFolder("Assets/Materials");
            EnsureFolder("Assets/Prefabs");

            FixStickmanFbxAndClips();
            var gear = CrowdCityCasualGearBuilder.BuildAllCasualAssets();
            CreateSkinningShaderGraph();
            Material mat = CreateOrUpdateCitizenMaterial();

            GameObject basePrefab = CreateCleanCitizenPrefab(PrefabPath, mat, gear.FightClip, null, null, null, null);
            CreateCleanCitizenPrefab(PrefabCPPath, mat, gear.FightClip, "Sock_CPBeanie", "Head/", gear.CPBeanieMesh, gear.CPBeanieMat);
            CreateCleanCitizenPrefab(PrefabSIPath, mat, gear.FightClip, "Sock_StoneIslandPatch", "LeftArm/", gear.StoneIslandMesh, gear.StoneIslandMat);
            CreateCleanCitizenPrefab(PrefabBurberryPath, mat, gear.FightClip, "Sock_BurberryScarf", "Neck/", gear.BurberryScarfMesh, gear.BurberryScarfMat);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[CrowdCityAssetSetup] Rig, Fight.anim, 3 casual gear prefabs, and CrowdCitizenPrefab ready.");
            return basePrefab;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string[] parts = path.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
        }

        public static void FixStickmanFbxAndClips()
        {
            var importer = AssetImporter.GetAtPath(StickmanFbxPath) as ModelImporter;
            if (importer == null)
            {
                throw new InvalidOperationException($"ModelImporter not found at {StickmanFbxPath}");
            }

            bool changed = false;
            if (importer.animationType != ModelImporterAnimationType.Human)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                changed = true;
            }
            if (importer.animationCompression != ModelImporterAnimationCompression.Off)
            {
                importer.animationCompression = ModelImporterAnimationCompression.Off;
                changed = true;
            }
            if (!importer.optimizeGameObjects)
            {
                importer.optimizeGameObjects = true;
                changed = true;
            }
            if (importer.optimizeBones)
            {
                // Prevents Unity from stripping unweighted LeftFoot/RightFoot bones required by Humanoid Avatar
                importer.optimizeBones = false;
                changed = true;
            }

            if (changed)
            {
                importer.SaveAndReimport();
            }

            Avatar avatar = AssetDatabase.LoadAssetAtPath<Avatar>(StickmanFbxPath);
            if (avatar == null || !avatar.isValid || !avatar.isHuman)
            {
                Debug.LogWarning($"[CrowdCityAssetSetup] Humanoid Avatar invalid ({avatar}), retrying with Generic fallback? Valid={avatar != null && avatar.isValid}");
            }
            else
            {
                Debug.Log($"[CrowdCityAssetSetup] Stickman Avatar verified: valid={avatar.isValid}, human={avatar.isHuman}");
            }

            string[] loopClipNames = { "Idle.anim", "Walk.anim", "Run.anim", "Run Fast.anim", "Yelling.anim" };
            foreach (string clipFile in loopClipNames)
            {
                string clipPath = $"{AnimFolder}/{clipFile}";
                AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                if (clip == null)
                {
                    Debug.LogWarning($"[CrowdCityAssetSetup] Missing clip at {clipPath}");
                    continue;
                }

                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                bool dirty = false;
                if (!settings.loopTime)
                {
                    settings.loopTime = true;
                    dirty = true;
                }
                if (!settings.keepOriginalPositionXZ)
                {
                    settings.keepOriginalPositionXZ = true;
                    dirty = true;
                }
                if (!settings.keepOriginalOrientation)
                {
                    settings.keepOriginalOrientation = true;
                    dirty = true;
                }
                if (dirty)
                {
                    AnimationUtility.SetAnimationClipSettings(clip, settings);
                    EditorUtility.SetDirty(clip);
                }
            }
            AssetDatabase.SaveAssets();
        }

        public static void CreateSkinningShaderGraph()
        {
            Assembly sgAsm = Assembly.Load("Unity.ShaderGraph.Editor");
            Assembly urpAsm = Assembly.Load("Unity.RenderPipelines.Universal.Editor");

            Type graphDataType = sgAsm.GetType("UnityEditor.ShaderGraph.GraphData");
            Type fileUtilsType = sgAsm.GetType("UnityEditor.ShaderGraph.FileUtilities");
            Type blockFieldsType = sgAsm.GetType("UnityEditor.ShaderGraph.BlockFields");
            Type categoryDataType = sgAsm.GetType("UnityEditor.ShaderGraph.CategoryData");
            Type targetType = sgAsm.GetType("UnityEditor.ShaderGraph.Target");
            Type blockFieldDescType = sgAsm.GetType("UnityEditor.ShaderGraph.BlockFieldDescriptor");
            Type blockNodeType = sgAsm.GetType("UnityEditor.ShaderGraph.BlockNode");
            Type abstractNodeType = sgAsm.GetType("UnityEditor.ShaderGraph.AbstractMaterialNode");
            Type colorPropType = sgAsm.GetType("UnityEditor.ShaderGraph.Internal.ColorShaderProperty");
            Type hlslDeclType = sgAsm.GetType("UnityEditor.ShaderGraph.Internal.HLSLDeclaration");
            Type propNodeType = sgAsm.GetType("UnityEditor.ShaderGraph.PropertyNode");

            Type urpTargetType = urpAsm.GetType("UnityEditor.Rendering.Universal.ShaderGraph.UniversalTarget");
            Type urpLitSubTargetType = urpAsm.GetType("UnityEditor.Rendering.Universal.ShaderGraph.UniversalLitSubTarget");
            Type skinNodeType = sgAsm.GetType("Latios.Kinemation.Editor.ShaderGraphNodes.LatiosVertexSkinningNode");

            if (graphDataType == null || urpTargetType == null || urpLitSubTargetType == null || skinNodeType == null)
            {
                throw new InvalidOperationException("Failed to resolve ShaderGraph / URP / LatiosVertexSkinningNode types via reflection.");
            }

            object graph = Activator.CreateInstance(graphDataType);
            graphDataType.GetMethod("AddContexts", BindingFlags.Public | BindingFlags.Instance).Invoke(graph, null);

            object urpTarget = Activator.CreateInstance(urpTargetType);
            urpTargetType.GetMethod("TrySetActiveSubTarget", BindingFlags.Public | BindingFlags.Instance)
                .Invoke(urpTarget, new object[] { urpLitSubTargetType });

            // Enable DOTS Instancing / GPU Resident Drawer friendly defaults on UniversalTarget if available
            var targetsArray = Array.CreateInstance(targetType, 1);
            targetsArray.SetValue(urpTarget, 0);

            Type vertDescType = blockFieldsType.GetNestedType("VertexDescription", BindingFlags.Public);
            Type surfDescType = blockFieldsType.GetNestedType("SurfaceDescription", BindingFlags.Public);

            var descriptors = Array.CreateInstance(blockFieldDescType, 9);
            descriptors.SetValue(vertDescType.GetField("Position").GetValue(null), 0);
            descriptors.SetValue(vertDescType.GetField("Normal").GetValue(null), 1);
            descriptors.SetValue(vertDescType.GetField("Tangent").GetValue(null), 2);
            descriptors.SetValue(surfDescType.GetField("BaseColor").GetValue(null), 3);
            descriptors.SetValue(surfDescType.GetField("NormalTS").GetValue(null), 4);
            descriptors.SetValue(surfDescType.GetField("Metallic").GetValue(null), 5);
            descriptors.SetValue(surfDescType.GetField("Smoothness").GetValue(null), 6);
            descriptors.SetValue(surfDescType.GetField("Emission").GetValue(null), 7);
            descriptors.SetValue(surfDescType.GetField("Occlusion").GetValue(null), 8);

            graphDataType.GetMethod("InitializeOutputs", BindingFlags.Public | BindingFlags.Instance)
                .Invoke(graph, new object[] { targetsArray, descriptors });

            object defaultCat = categoryDataType.GetMethod("DefaultCategory", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { null });
            graphDataType.GetMethod("AddCategory", BindingFlags.Public | BindingFlags.Instance).Invoke(graph, new object[] { defaultCat });
            graphDataType.GetProperty("path", BindingFlags.Public | BindingFlags.Instance).SetValue(graph, "Shader Graphs");

            // Add _BaseColor Hybrid Per Instance Color property (for URPMaterialPropertyBaseColor)
            object baseColorProp = Activator.CreateInstance(colorPropType, true);
            SetProp(baseColorProp, "sgVersion", 3);
            SetProp(baseColorProp, "displayName", "BaseColor");
            SetProp(baseColorProp, "overrideReferenceName", "_BaseColor");
            SetProp(baseColorProp, "overrideHLSLDeclaration", true);
            SetProp(baseColorProp, "hlslDeclarationOverride", Enum.Parse(hlslDeclType, "HybridPerInstance"));
            SetProp(baseColorProp, "value", Color.white);
            graphDataType.GetMethod("AddGraphInput", BindingFlags.Public | BindingFlags.Instance)
                .Invoke(graph, new object[] { baseColorProp, -1 });

            // Create nodes (leave LatiosVertexSkinningNode input slots 0..2 unconnected so it uses built-in Object space defaults)
            MethodInfo addNodeMethod = graphDataType.GetMethod("AddNode", BindingFlags.Public | BindingFlags.Instance);
            object skinNode = Activator.CreateInstance(skinNodeType, true);
            object colorPropNode = Activator.CreateInstance(propNodeType, true);

            // Configure LatiosVertexSkinningNode: Matrix (0) & Current (0)
            Type algoEnum = skinNodeType.GetNestedType("Algorithm", BindingFlags.Public);
            Type srcEnum = skinNodeType.GetNestedType("Source", BindingFlags.Public);
            SetProp(skinNode, "algorithm", Enum.Parse(algoEnum, "Matrix"));
            SetProp(skinNode, "source", Enum.Parse(srcEnum, "Current"));

            SetNodePos(skinNode, new Vector2(-320, 0));
            SetNodePos(colorPropNode, new Vector2(-320, 320));

            addNodeMethod.Invoke(graph, new object[] { skinNode });
            addNodeMethod.Invoke(graph, new object[] { colorPropNode });

            SetProp(colorPropNode, "property", baseColorProp);

            // Find BlockNodes for Vertex & Surface
            MethodInfo getNodesGeneric = graphDataType.GetMethod("GetNodes", BindingFlags.Public | BindingFlags.Instance)
                .MakeGenericMethod(blockNodeType);
            var blocks = (IEnumerable)getNodesGeneric.Invoke(graph, null);

            object blockPos = null, blockNorm = null, blockTan = null, blockBaseColor = null, blockSmooth = null;
            foreach (object b in blocks)
            {
                object desc = blockNodeType.GetProperty("descriptor", BindingFlags.Public | BindingFlags.Instance).GetValue(b);
                string descName = blockFieldDescType.GetProperty("name").GetValue(desc) as string;
                if (descName == "Position") blockPos = b;
                else if (descName == "Normal") blockNorm = b;
                else if (descName == "Tangent") blockTan = b;
                else if (descName == "BaseColor") blockBaseColor = b;
                else if (descName == "Smoothness") blockSmooth = b;
            }

            // Set Smoothness directly on SurfaceDescription.Smoothness block
            if (blockSmooth != null)
            {
                var smoothSlot = FindSlot(blockSmooth, 0);
                if (smoothSlot != null)
                {
                    SetProp(smoothSlot, "value", 0.35f);
                }
            }

            // Connect LatiosVertexSkinningNode outputs (Object-space skinned vertices) -> Vertex Blocks
            Connect(graphDataType, graph, skinNode, 3, blockPos, 0);
            Connect(graphDataType, graph, skinNode, 4, blockNorm, 0);
            Connect(graphDataType, graph, skinNode, 5, blockTan, 0);

            // Connect _BaseColor -> BaseColor Block
            Connect(graphDataType, graph, colorPropNode, 0, blockBaseColor, 0);

            fileUtilsType.GetMethod("WriteShaderGraphToDisk", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { ShaderGraphPath, graph });

            AssetDatabase.ImportAsset(ShaderGraphPath, ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.Refresh();
        }

        private static void SetProp(object target, string propName, object value)
        {
            var t = target.GetType();
            var p = t.GetProperty(propName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (p != null && p.CanWrite)
            {
                p.SetValue(target, value);
                return;
            }
            var f = t.GetField(propName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (f != null)
            {
                f.SetValue(target, value);
            }
        }

        private static void SetNodePos(object node, Vector2 pos)
        {
            var drawStateProp = node.GetType().GetProperty("drawState", BindingFlags.Public | BindingFlags.Instance);
            if (drawStateProp == null) return;
            object drawState = drawStateProp.GetValue(node);
            var posProp = drawState.GetType().GetProperty("position", BindingFlags.Public | BindingFlags.Instance);
            if (posProp != null)
            {
                Rect r = (Rect)posProp.GetValue(drawState);
                r.position = pos;
                posProp.SetValue(drawState, r);
                drawStateProp.SetValue(node, drawState);
            }
        }

        private static object FindSlot(object node, int slotId)
        {
            MethodInfo findSlot = null;
            foreach (var m in node.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (m.Name == "FindSlot" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1)
                {
                    findSlot = m;
                    break;
                }
            }
            if (findSlot == null) return null;

            Type matSlotType = Assembly.Load("Unity.ShaderGraph.Editor").GetType("UnityEditor.ShaderGraph.MaterialSlot");
            var generic = findSlot.MakeGenericMethod(matSlotType);
            return generic.Invoke(node, new object[] { slotId });
        }

        private static void Connect(Type graphDataType, object graph, object fromNode, int fromSlotId, object toNode, int toSlotId)
        {
            if (fromNode == null || toNode == null) return;
            object fromSlot = FindSlot(fromNode, fromSlotId);
            object toSlot = FindSlot(toNode, toSlotId);
            if (fromSlot == null || toSlot == null)
            {
                Debug.LogWarning($"[CrowdCityAssetSetup] Could not find slot {fromSlotId}->{toSlotId} on {fromNode.GetType().Name}->{toNode.GetType().Name}");
                return;
            }

            object fromRef = fromSlot.GetType().GetProperty("slotReference", BindingFlags.Public | BindingFlags.Instance).GetValue(fromSlot);
            object toRef = toSlot.GetType().GetProperty("slotReference", BindingFlags.Public | BindingFlags.Instance).GetValue(toSlot);

            graphDataType.GetMethod("Connect", BindingFlags.Public | BindingFlags.Instance)
                .Invoke(graph, new object[] { fromRef, toRef });
        }

        public static Material CreateOrUpdateCitizenMaterial()
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderGraphPath);
            if (shader == null)
            {
                throw new InvalidOperationException($"Compiled ShaderGraph shader not found at {ShaderGraphPath}");
            }

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, MaterialPath);
            }
            else
            {
                mat.shader = shader;
            }

            if (mat.HasProperty("_BaseColor"))
            {
                mat.SetColor("_BaseColor", Color.white);
            }
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        public static GameObject CreateCleanCitizenPrefab(
            string prefabPath,
            Material mat,
            AnimationClip fightClip,
            string socketName,
            string reverseBonePath,
            Mesh gearMesh,
            Material gearMat)
        {
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(StickmanFbxPath);
            if (fbx == null)
            {
                throw new InvalidOperationException($"Stickman FBX not found at {StickmanFbxPath}");
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
            instance.name = System.IO.Path.GetFileNameWithoutExtension(prefabPath);
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            var animator = instance.GetComponent<Animator>();
            if (animator == null)
            {
                animator = instance.AddComponent<Animator>();
            }
            animator.runtimeAnimatorController = null;
            animator.applyRootMotion = false;
            animator.avatar = AssetDatabase.LoadAssetAtPath<Avatar>(StickmanFbxPath);

            var smr = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr != null)
            {
                if (mat != null)
                {
                    smr.sharedMaterial = mat;
                }
                if (smr.gameObject.GetComponent<CitizenMeshColorAuthoring>() == null)
                {
                    smr.gameObject.AddComponent<CitizenMeshColorAuthoring>();
                }
            }

            // Attach casual gear to bone via Latios Kinemation SocketAuthoring (driven in Burst by UpdateSocketsSystem)
            if (!string.IsNullOrEmpty(reverseBonePath) && gearMesh != null && gearMat != null)
            {
                GameObject sockGO = new GameObject(socketName);
                sockGO.transform.SetParent(instance.transform, false);

                var sock = sockGO.AddComponent<Latios.Kinemation.Authoring.SocketAuthoring>();
                sock.useReversePath = true;
                sock.reversePathStartsWith = reverseBonePath;

                var mf = sockGO.AddComponent<MeshFilter>();
                mf.sharedMesh = gearMesh;
                var mr = sockGO.AddComponent<MeshRenderer>();
                mr.sharedMaterial = gearMat;
            }

            var clipsAuth = instance.AddComponent<AnimationClipsAuthoring>();
            clipsAuth.clips = new List<AnimationClip>
            {
                AssetDatabase.LoadAssetAtPath<AnimationClip>($"{AnimFolder}/Idle.anim"),
                AssetDatabase.LoadAssetAtPath<AnimationClip>($"{AnimFolder}/Walk.anim"),
                AssetDatabase.LoadAssetAtPath<AnimationClip>($"{AnimFolder}/Run.anim"),
                AssetDatabase.LoadAssetAtPath<AnimationClip>($"{AnimFolder}/Yelling.anim"),
                fightClip != null ? fightClip : AssetDatabase.LoadAssetAtPath<AnimationClip>(CrowdCityCasualGearBuilder.FightClipPath)
            };

            var stateAuth = instance.AddComponent<AnimationStateAuthoring>();
            stateAuth.InitialClipID = CrowdConstants.ClipIdle;
            stateAuth.InitialSpeed = 1f;

            instance.AddComponent<AnimationTransitionAuthoring>();

            var citizenAuth = instance.AddComponent<CitizenAuthoring>();
            citizenAuth.BaseSpeed = 8.8f;

            GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
            UnityEngine.Object.DestroyImmediate(instance);
            return savedPrefab;
        }
    }
}
