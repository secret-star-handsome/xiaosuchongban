using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using VRM10.MToon10;

namespace Xiaosu.Bootstrap.Editor
{
    /// <summary>
    /// Builds the FUMI-45 DesktopPetDemo scene with the Windows transparency settings
    /// (D3D11 only, BitBlt model) without changing the BaselineDemo/FUMI-42 build defaults.
    /// Lives in the Bootstrap editor assembly: the build script belongs to the Unity host
    /// layer and must not make Xiaosu.Platform.Editor depend on Xiaosu.Bootstrap.
    /// </summary>
    public static class DesktopPetBuild
    {
        private const string ScenePath = "Assets/_Project/Scenes/DesktopPetDemo.unity";
        private const string AvatarScenePath = "Assets/_Project/Scenes/AvatarPetDemo.unity";
        private const string M1ScenePath = "Assets/_Project/Scenes/M1PetDemo.unity";
        private const string SceneFolder = "Assets/_Project/Scenes";
        private const string MaterialFolder = "Assets/_Project/Bootstrap/Resources";
        private const string MaterialPath = MaterialFolder + "/DesktopPetPlaceholder.mat";
        private const string UnlitShaderName = "Universal Render Pipeline/Unlit";
        private const string RendererPath = "Assets/Settings/PC_Renderer.asset";
        private const string MToonUrpShaderName = "VRM10/Universal Render Pipeline/MToon10";
        private static readonly string[] VrmRuntimeShaderNames =
        {
            MToonUrpShaderName,
            "Universal Render Pipeline/Lit",
            "UniGLTF/UniUnlit"
        };

        [MenuItem("Xiaosu/FUMI-46/Create Avatar Pet Demo Scene")]
        public static void CreateAvatarDemoScene()
        {
            EnsureAvatarDemoScene(true);
            EnsureVrmRenderSetup();
        }

        [MenuItem("Xiaosu/FUMI-50/Create M1 Pet Demo Scene")]
        public static void CreateM1DemoScene()
        {
            EnsureM1DemoScene(true);
            EnsureVrmRenderSetup();
        }

        [MenuItem("Xiaosu/FUMI-45/Create Desktop Pet Demo Scene")]
        public static void CreateDemoScene()
        {
            EnsureDemoScene(true);
        }

        [MenuItem("Xiaosu/FUMI-45/Build Windows Desktop Pet")]
        public static void BuildWindows()
        {
            if (!EnsureDemoScene(false))
            {
                Debug.LogWarning("[Xiaosu.FUMI-45] Build cancelled: the open scene was not saved.");
                return;
            }

            EnsurePlaceholderMaterial();

            bool oldDefaultApis = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64);
            GraphicsDeviceType[] oldApis = PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64);
            bool oldFlipModel = PlayerSettings.useFlipModelSwapchain;
            FullScreenMode oldFullScreenMode = PlayerSettings.fullScreenMode;
            int oldWidth = PlayerSettings.defaultScreenWidth;
            int oldHeight = PlayerSettings.defaultScreenHeight;
            bool oldRunInBackground = PlayerSettings.runInBackground;
            bool oldVisibleInBackground = PlayerSettings.visibleInBackground;
            bool oldResizable = PlayerSettings.resizableWindow;
            bool oldAllowFullscreenSwitch = PlayerSettings.allowFullscreenSwitch;
            bool oldForceSingleInstance = PlayerSettings.forceSingleInstance;
            ScriptingImplementation oldBackend =
                PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone);

            try
            {
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
                PlayerSettings.SetGraphicsAPIs(
                    BuildTarget.StandaloneWindows64,
                    new[] { GraphicsDeviceType.Direct3D11 });
                PlayerSettings.useFlipModelSwapchain = false;
                PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
                PlayerSettings.defaultScreenWidth = 200;
                PlayerSettings.defaultScreenHeight = 200;
                PlayerSettings.runInBackground = true;
                PlayerSettings.visibleInBackground = true;
                PlayerSettings.resizableWindow = false;
                PlayerSettings.allowFullscreenSwitch = false;
                PlayerSettings.forceSingleInstance = true;
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string outputDir = Path.Combine(projectRoot, "Build", "Win64");
                Directory.CreateDirectory(outputDir);

                var options = new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = Path.Combine(outputDir, "XiaosuDesktopPet.exe"),
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.None
                };

                BuildReport report = BuildPipeline.BuildPlayer(options);
                BuildSummary summary = report.summary;
                Debug.Log(string.Format(
                    "[Xiaosu.FUMI-45] Build result={0} size={1} errors={2} output={3}",
                    summary.result, summary.totalSize, summary.totalErrors, summary.outputPath));

                if (summary.result != BuildResult.Succeeded)
                {
                    // Only batch/CI runs may terminate the process; quitting the Editor from
                    // an interactive menu action would discard the developer's unsaved work.
                    if (Application.isBatchMode)
                    {
                        EditorApplication.Exit(1);
                    }
                    else
                    {
                        Debug.LogError(
                            "[Xiaosu.FUMI-45] Build failed: " + summary.result +
                            ". See the Build Report for details.");
                    }
                }
            }
            finally
            {
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, oldDefaultApis);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, oldApis);
                PlayerSettings.useFlipModelSwapchain = oldFlipModel;
                PlayerSettings.fullScreenMode = oldFullScreenMode;
                PlayerSettings.defaultScreenWidth = oldWidth;
                PlayerSettings.defaultScreenHeight = oldHeight;
                PlayerSettings.runInBackground = oldRunInBackground;
                PlayerSettings.visibleInBackground = oldVisibleInBackground;
                PlayerSettings.resizableWindow = oldResizable;
                PlayerSettings.allowFullscreenSwitch = oldAllowFullscreenSwitch;
                PlayerSettings.forceSingleInstance = oldForceSingleInstance;
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, oldBackend);
                AssetDatabase.SaveAssets();
            }
        }

        [MenuItem("Xiaosu/FUMI-46/Build Windows Avatar Pet")]
        public static void BuildWindowsAvatar()
        {
            if (!EnsureAvatarDemoScene(false))
            {
                Debug.LogWarning("[Xiaosu.FUMI-46] Build cancelled: the open scene was not saved.");
                return;
            }

            EnsureVrmRenderSetup();

            bool oldDefaultApis = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64);
            GraphicsDeviceType[] oldApis = PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64);
            bool oldFlipModel = PlayerSettings.useFlipModelSwapchain;
            FullScreenMode oldFullScreenMode = PlayerSettings.fullScreenMode;
            int oldWidth = PlayerSettings.defaultScreenWidth;
            int oldHeight = PlayerSettings.defaultScreenHeight;
            bool oldRunInBackground = PlayerSettings.runInBackground;
            bool oldVisibleInBackground = PlayerSettings.visibleInBackground;
            bool oldResizable = PlayerSettings.resizableWindow;
            bool oldAllowFullscreenSwitch = PlayerSettings.allowFullscreenSwitch;
            bool oldForceSingleInstance = PlayerSettings.forceSingleInstance;
            ScriptingImplementation oldBackend =
                PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone);

            try
            {
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
                PlayerSettings.SetGraphicsAPIs(
                    BuildTarget.StandaloneWindows64,
                    new[] { GraphicsDeviceType.Direct3D11 });
                PlayerSettings.useFlipModelSwapchain = false;
                PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
                PlayerSettings.defaultScreenWidth = 260;
                PlayerSettings.defaultScreenHeight = 320;
                PlayerSettings.runInBackground = true;
                PlayerSettings.visibleInBackground = true;
                PlayerSettings.resizableWindow = false;
                PlayerSettings.allowFullscreenSwitch = false;
                PlayerSettings.forceSingleInstance = true;
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string outputDir = Path.Combine(projectRoot, "Build", "Win64");
                Directory.CreateDirectory(outputDir);

                var options = new BuildPlayerOptions
                {
                    scenes = new[] { AvatarScenePath },
                    locationPathName = Path.Combine(outputDir, "XiaosuAvatarPet.exe"),
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.None
                };

                BuildReport report = BuildPipeline.BuildPlayer(options);
                BuildSummary summary = report.summary;
                Debug.Log(string.Format(
                    "[Xiaosu.FUMI-46] Build result={0} size={1} errors={2} output={3}",
                    summary.result, summary.totalSize, summary.totalErrors, summary.outputPath));

                if (summary.result != BuildResult.Succeeded)
                {
                    if (Application.isBatchMode)
                    {
                        EditorApplication.Exit(1);
                    }
                    else
                    {
                        Debug.LogError(
                            "[Xiaosu.FUMI-46] Build failed: " + summary.result +
                            ". See the Build Report for details.");
                    }
                }
            }
            finally
            {
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, oldDefaultApis);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, oldApis);
                PlayerSettings.useFlipModelSwapchain = oldFlipModel;
                PlayerSettings.fullScreenMode = oldFullScreenMode;
                PlayerSettings.defaultScreenWidth = oldWidth;
                PlayerSettings.defaultScreenHeight = oldHeight;
                PlayerSettings.runInBackground = oldRunInBackground;
                PlayerSettings.visibleInBackground = oldVisibleInBackground;
                PlayerSettings.resizableWindow = oldResizable;
                PlayerSettings.allowFullscreenSwitch = oldAllowFullscreenSwitch;
                PlayerSettings.forceSingleInstance = oldForceSingleInstance;
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, oldBackend);
                AssetDatabase.SaveAssets();
            }
        }

        [MenuItem("Xiaosu/FUMI-50/Build Windows M1 Pet")]
        public static void BuildWindowsM1()
        {
            if (!EnsureM1DemoScene(false))
            {
                Debug.LogWarning("[Xiaosu.FUMI-50] Build cancelled: the open scene was not saved.");
                return;
            }

            EnsureVrmRenderSetup();

            bool oldDefaultApis = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64);
            GraphicsDeviceType[] oldApis = PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64);
            bool oldFlipModel = PlayerSettings.useFlipModelSwapchain;
            FullScreenMode oldFullScreenMode = PlayerSettings.fullScreenMode;
            int oldWidth = PlayerSettings.defaultScreenWidth;
            int oldHeight = PlayerSettings.defaultScreenHeight;
            bool oldRunInBackground = PlayerSettings.runInBackground;
            bool oldVisibleInBackground = PlayerSettings.visibleInBackground;
            bool oldResizable = PlayerSettings.resizableWindow;
            bool oldAllowFullscreenSwitch = PlayerSettings.allowFullscreenSwitch;
            bool oldForceSingleInstance = PlayerSettings.forceSingleInstance;
            ScriptingImplementation oldBackend =
                PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone);

            try
            {
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
                PlayerSettings.SetGraphicsAPIs(
                    BuildTarget.StandaloneWindows64,
                    new[] { GraphicsDeviceType.Direct3D11 });
                PlayerSettings.useFlipModelSwapchain = false;
                PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
                PlayerSettings.defaultScreenWidth = 340;
                PlayerSettings.defaultScreenHeight = 480;
                PlayerSettings.runInBackground = true;
                PlayerSettings.visibleInBackground = true;
                PlayerSettings.resizableWindow = false;
                PlayerSettings.allowFullscreenSwitch = false;
                PlayerSettings.forceSingleInstance = true;
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string outputDir = Path.Combine(projectRoot, "Build", "Win64");
                Directory.CreateDirectory(outputDir);

                var options = new BuildPlayerOptions
                {
                    scenes = new[] { M1ScenePath },
                    locationPathName = Path.Combine(outputDir, "XiaosuM1Pet.exe"),
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.None
                };

                BuildReport report = BuildPipeline.BuildPlayer(options);
                BuildSummary summary = report.summary;
                Debug.Log(string.Format(
                    "[Xiaosu.FUMI-50] Build result={0} size={1} errors={2} output={3}",
                    summary.result, summary.totalSize, summary.totalErrors, summary.outputPath));

                if (summary.result != BuildResult.Succeeded)
                {
                    if (Application.isBatchMode)
                    {
                        EditorApplication.Exit(1);
                    }
                    else
                    {
                        Debug.LogError(
                            "[Xiaosu.FUMI-50] Build failed: " + summary.result +
                            ". See the Build Report for details.");
                    }
                }
            }
            finally
            {
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, oldDefaultApis);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, oldApis);
                PlayerSettings.useFlipModelSwapchain = oldFlipModel;
                PlayerSettings.fullScreenMode = oldFullScreenMode;
                PlayerSettings.defaultScreenWidth = oldWidth;
                PlayerSettings.defaultScreenHeight = oldHeight;
                PlayerSettings.runInBackground = oldRunInBackground;
                PlayerSettings.visibleInBackground = oldVisibleInBackground;
                PlayerSettings.resizableWindow = oldResizable;
                PlayerSettings.allowFullscreenSwitch = oldAllowFullscreenSwitch;
                PlayerSettings.forceSingleInstance = oldForceSingleInstance;
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, oldBackend);
                AssetDatabase.SaveAssets();
            }
        }

        /// <summary>
        /// Returns false only when an interactive user declined to save the open scene.
        /// </summary>
        private static bool EnsureDemoScene(bool force)
        {
            if (!force && AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null) return true;

            if (!Application.isBatchMode &&
                !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return false;
            }

            if (!AssetDatabase.IsValidFolder(SceneFolder))
            {
                if (!AssetDatabase.IsValidFolder("Assets/_Project"))
                {
                    AssetDatabase.CreateFolder("Assets", "_Project");
                }
                AssetDatabase.CreateFolder("Assets/_Project", "Scenes");
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var host = new GameObject("DesktopPetHost");
            host.AddComponent<DesktopPetHost>();
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Xiaosu.FUMI-45] Created " + ScenePath);
            return true;
        }

        private static bool EnsureAvatarDemoScene(bool force)
        {
            if (!force && AssetDatabase.LoadAssetAtPath<SceneAsset>(AvatarScenePath) != null) return true;

            if (!Application.isBatchMode &&
                !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return false;
            }

            if (!AssetDatabase.IsValidFolder(SceneFolder))
            {
                if (!AssetDatabase.IsValidFolder("Assets/_Project"))
                {
                    AssetDatabase.CreateFolder("Assets", "_Project");
                }
                AssetDatabase.CreateFolder("Assets/_Project", "Scenes");
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var host = new GameObject("AvatarPetHost");
            host.AddComponent<AvatarPetHost>();
            EditorSceneManager.SaveScene(scene, AvatarScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Xiaosu.FUMI-46] Created " + AvatarScenePath);
            return true;
        }

        private static bool EnsureM1DemoScene(bool force)
        {
            if (!force && AssetDatabase.LoadAssetAtPath<SceneAsset>(M1ScenePath) != null) return true;

            if (!Application.isBatchMode &&
                !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return false;
            }

            if (!AssetDatabase.IsValidFolder(SceneFolder))
            {
                if (!AssetDatabase.IsValidFolder("Assets/_Project"))
                {
                    AssetDatabase.CreateFolder("Assets", "_Project");
                }
                AssetDatabase.CreateFolder("Assets/_Project", "Scenes");
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var host = new GameObject("M1PetHost");
            host.AddComponent<M1PetHost>();
            EditorSceneManager.SaveScene(scene, M1ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Xiaosu.FUMI-50] Created " + M1ScenePath);
            return true;
        }

        /// <summary>
        /// UniVRM loads MToon materials at runtime via Shader.Find, so the URP MToon10 shader
        /// must be in Always Included Shaders or it gets stripped from player builds. The
        /// URP renderer also needs MToonOutlineRenderFeature for MToon outline passes.
        /// </summary>
        private static void EnsureVrmRenderSetup()
        {
            try
            {
                UniversalRendererData rendererData =
                    AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
                if (rendererData != null &&
                    !rendererData.rendererFeatures.OfType<MToonOutlineRenderFeature>().Any())
                {
                    var feature = ScriptableObject.CreateInstance<MToonOutlineRenderFeature>();
                    feature.name = "MToonOutlineRenderFeature";
                    AssetDatabase.AddObjectToAsset(feature, rendererData);
                    rendererData.rendererFeatures.Add(feature);
                    EditorUtility.SetDirty(rendererData);
                    AssetDatabase.SaveAssets();
                    Debug.Log("[Xiaosu.FUMI-46] Added MToonOutlineRenderFeature to " + RendererPath);
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Xiaosu.FUMI-46] Could not add MToonOutlineRenderFeature: " + exception.Message);
            }

            UnityEngine.Object[] graphicsAssets =
                AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (graphicsAssets == null || graphicsAssets.Length == 0) return;

            var serialized = new SerializedObject(graphicsAssets[0]);
            SerializedProperty list = serialized.FindProperty("m_AlwaysIncludedShaders");
            if (list == null || !list.isArray) return;

            bool changed = false;
            foreach (string shaderName in VrmRuntimeShaderNames)
            {
                Shader shader = Shader.Find(shaderName);
                if (shader == null)
                {
                    Debug.LogWarning("[Xiaosu.FUMI-46] Runtime shader not found: " + shaderName);
                    continue;
                }

                bool found = false;
                for (int i = 0; i < list.arraySize; i++)
                {
                    if (list.GetArrayElementAtIndex(i).objectReferenceValue == shader)
                    {
                        found = true;
                        break;
                    }
                }

                if (found) continue;

                list.InsertArrayElementAtIndex(list.arraySize);
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
                changed = true;
                Debug.Log("[Xiaosu.FUMI-46] Added " + shaderName + " to Always Included Shaders");
            }

            if (!changed) return;
            serialized.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
        }

        private static void EnsurePlaceholderMaterial()
        {
            if (AssetDatabase.LoadAssetAtPath<Material>(MaterialPath) != null) return;

            if (!AssetDatabase.IsValidFolder(MaterialFolder))
            {
                if (!AssetDatabase.IsValidFolder("Assets/_Project/Bootstrap"))
                {
                    Debug.LogWarning("[Xiaosu.FUMI-45] Bootstrap folder missing; cannot create placeholder material.");
                    return;
                }
                AssetDatabase.CreateFolder("Assets/_Project/Bootstrap", "Resources");
            }

            Shader shader = Shader.Find(UnlitShaderName);
            if (shader == null)
            {
                Debug.LogWarning("[Xiaosu.FUMI-45] URP Unlit shader not found; placeholder will use a fallback.");
                return;
            }

            var material = new Material(shader);
            material.SetColor("_BaseColor", new Color(1f, 0.478f, 0.102f, 1f));
            material.SetColor("_Color", new Color(1f, 0.478f, 0.102f, 1f));
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_Blend", 0f);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.SetFloat("_Cull", (float)CullMode.Off);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Transparent;
            AssetDatabase.CreateAsset(material, MaterialPath);
            AssetDatabase.SaveAssets();
            Debug.Log("[Xiaosu.FUMI-45] Created " + MaterialPath);
        }
    }
}
