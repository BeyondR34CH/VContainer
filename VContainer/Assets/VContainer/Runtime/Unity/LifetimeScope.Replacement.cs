using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using VContainer.Diagnostics;

namespace VContainer.Unity
{
    public partial class LifetimeScope
    {
        public ScopeReplacementResult<LifetimeScope> Replace(IReadOnlyList<object> instances,
            Action<IContainerBuilder> installation = null, string scopeName = null)
            => Replace<LifetimeScope>(instances, installation, scopeName);

        public ScopeReplacementResult<TScope> Replace<TScope>(IReadOnlyList<object> instances,
            Action<IContainerBuilder> installation = null, string scopeName = null)
            where TScope : LifetimeScope
        {
            if (Container == null || building || disposing)
            {
                throw new InvalidOperationException("Only a built, active scope can be replaced.");
            }
            var replacementObject = new GameObject(scopeName ?? name);
            var activate = gameObject.activeSelf;
            replacementObject.SetActive(false);
            if (!IsRoot && replacementObject.scene != gameObject.scene)
            {
                SceneManager.MoveGameObjectToScene(replacementObject, gameObject.scene);
            }
            replacementObject.transform.SetParent(transform.parent, false);
            var replacement = replacementObject.AddComponent<TScope>();
            replacement.autoRun = false;
            replacement.Parent = Parent;
            replacement.parentReference.Object = Parent;
            replacement.building = true;
            ScopeReplacementResult<IObjectResolver> result;
            try
            {
                replacement.InitializeDiagnostics();
                result = ScopeReplacement.Replace(Container, instances, builder =>
                {
                    builder.ApplicationOrigin = replacement;
                    builder.Diagnostics = VContainerSettings.DiagnosticsEnabled
                        ? DiagnositcsContext.GetCollector(replacement.scopeName) : null;
                    builder.RegisterBuildCallback(replacement.SetContainer);
                    replacement.InstallTo(builder);
                    installation?.Invoke(builder);
                }, _ =>
                {
                    replacement.building = false;
                    VContainerSettings.ReplaceRootLifetimeScopeInstance(this, replacement);
                }, container =>
                {
                    if (replacement == null || !ReferenceEquals(replacement.Container, container))
                    {
                        throw new ObjectDisposedException(nameof(LifetimeScope));
                    }
                });
            }
            catch (Exception buildException)
            {
                replacement.building = false;
                try
                {
                    replacement.Dispose();
                }
                catch (Exception cleanupException)
                {
                    throw new AggregateException(buildException, cleanupException);
                }
                throw;
            }

            var errors = new List<Exception>(result.CleanupErrors);
            try
            {
                replacementObject.SetActive(activate);
                AwakeWaitingChildren(replacement);
            }
            catch (Exception exception)
            {
                // Ownership is committed. Keep the new scope available even if activation fails.
                errors.Add(exception);
            }
            return new ScopeReplacementResult<TScope>(replacement, errors.AsReadOnly());
        }
    }
}
