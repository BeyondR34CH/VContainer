using System;
using UnityEngine;

namespace VContainer.Unity
{
    public sealed class VContainerSettings : ScriptableObject
    {
        public const string ResourceName = "VContainerSettings";
        public const string AssetPath = "Assets/VContainer/Resources/VContainerSettings.asset";

        public static VContainerSettings Instance
        {
            get
            {
                if (instance == null)
                {
                    instance = Resources.Load<VContainerSettings>(ResourceName);
                }
                return instance;
            }
        }

        public static bool DiagnosticsEnabled => Instance != null && Instance.EnableDiagnostics;

        public static LifetimeScope RootLifetimeScopeInstance
        {
            get
            {
                if (rootLifetimeScopeInstance == null)
                {
                    rootLifetimeScopeInstance = null;
                }
                return rootLifetimeScopeInstance;
            }
            set
            {
                if (creatingRoot)
                {
                    throw new InvalidOperationException("The configured root is still being created.");
                }
                if (!ReferenceEquals(value, null))
                {
                    if (value == null)
                    {
                        throw new ArgumentException("A destroyed scope cannot be registered as the root.", nameof(value));
                    }
                    value.ValidateRoot();
                }
                rootLifetimeScopeInstance = value;
            }
        }

        static VContainerSettings instance;
        static LifetimeScope rootLifetimeScopeInstance;
        static bool creatingRoot;

        [SerializeField]
        [Tooltip("Set the Prefab to be the parent of the entire Project.")]
        public LifetimeScope RootLifetimeScope;

        [SerializeField]
        [Tooltip("Enables the collection of information that can be viewed in the VContainerDiagnosticsWindow. Note: Performance degradation")]
        public bool EnableDiagnostics;

        [SerializeField]
        [Tooltip("Disables script modification for LifetimeScope scripts.")]
        public bool DisableScriptModifier;

        [SerializeField]
        [Tooltip("Removes (Clone) postfix in IObjectResolver.Instantiate() and IContainerBuilder.RegisterComponentInNewPrefab().")]
        public bool RemoveClonePostfix;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetRuntimeState()
        {
            instance = null;
            rootLifetimeScopeInstance = null;
            creatingRoot = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void RuntimeInitialize()
        {
            var settings = Instance;
            if (settings != null && settings.RootLifetimeScope != null && settings.RootLifetimeScope.autoRun)
            {
                settings.GetOrCreateRootLifetimeScopeInstance();
            }
        }

        public LifetimeScope GetOrCreateRootLifetimeScopeInstance()
        {
            if (RootLifetimeScopeInstance != null || RootLifetimeScope == null)
            {
                return rootLifetimeScopeInstance;
            }
            if (creatingRoot)
            {
                throw new InvalidOperationException("The configured root is still being created.");
            }
            creatingRoot = true;
            LifetimeScope candidate = null;
            try
            {
                using (new ObjectResolverUnityExtensions.PrefabDirtyScope(RootLifetimeScope.gameObject))
                {
                    var activeBefore = RootLifetimeScope.gameObject.activeSelf;
                    try
                    {
                        RootLifetimeScope.gameObject.SetActive(false);
                        candidate = Instantiate(RootLifetimeScope);
                    }
                    finally
                    {
                        RootLifetimeScope.gameObject.SetActive(activeBefore);
                    }
                }
                if (RemoveClonePostfix)
                {
                    candidate.name = RootLifetimeScope.name;
                }
                var autoRun = candidate.autoRun;
                candidate.autoRun = false;
                if (Application.isPlaying)
                {
                    DontDestroyOnLoad(candidate.gameObject);
                }
                candidate.BuildRoot();
                candidate.ValidateRoot();
                rootLifetimeScopeInstance = candidate;
                candidate.gameObject.SetActive(true);
                candidate.autoRun = autoRun;
                candidate.ValidateRoot();
            }
            catch (Exception buildException)
            {
                if (!ReferenceEquals(candidate, null))
                {
                    try
                    {
                        candidate.Dispose();
                    }
                    catch (Exception cleanupException)
                    {
                        throw new AggregateException(buildException, cleanupException);
                    }
                }
                throw;
            }
            finally
            {
                creatingRoot = false;
            }
            LifetimeScope.AwakeWaitingChildren(candidate);
            return candidate;
        }

        public bool IsRootLifetimeScopeInstance(LifetimeScope lifetimeScope)
            => lifetimeScope != null && ReferenceEquals(rootLifetimeScopeInstance, lifetimeScope);

        internal static void ClearRoot(LifetimeScope scope)
        {
            if (ReferenceEquals(rootLifetimeScopeInstance, scope))
            {
                rootLifetimeScopeInstance = null;
            }
        }
    }
}
