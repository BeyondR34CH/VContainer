using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using VContainer.Diagnostics;

namespace VContainer.Unity
{
    public partial class LifetimeScope
    {
        public SuccessorResult<LifetimeScope> CreateSuccessor(
            Action<IContainerBuilder> installation = null, string scopeName = null)
            => CreateSuccessor<LifetimeScope>(installation, scopeName);

        public SuccessorResult<TScope> CreateSuccessor<TScope>(
            Action<IContainerBuilder> installation = null, string scopeName = null)
            where TScope : LifetimeScope
        {
            if (Container == null || building || disposing)
            {
                throw new InvalidOperationException("Only a built, active scope can create a successor.");
            }
            var successorObject = new GameObject(scopeName ?? name);
            var activate = gameObject.activeSelf;
            successorObject.SetActive(false);
            if (!IsRoot && successorObject.scene != gameObject.scene)
            {
                SceneManager.MoveGameObjectToScene(successorObject, gameObject.scene);
            }
            successorObject.transform.SetParent(transform.parent, false);
            var successor = successorObject.AddComponent<TScope>();
            successor.autoRun = false;
            successor.Parent = Parent;
            successor.parentReference.Object = Parent;
            successor.building = true;
            SuccessorResult<IObjectResolver> result;
            try
            {
                successor.InitializeDiagnostics();
                result = ScopeSuccessor.Create(Container, builder =>
                {
                    builder.ApplicationOrigin = successor;
                    builder.Diagnostics = VContainerSettings.DiagnosticsEnabled
                        ? DiagnositcsContext.GetCollector(successor.scopeName) : null;
                    builder.RegisterBuildCallback(successor.SetContainer);
                    successor.InstallTo(builder);
                    installation?.Invoke(builder);
                }, _ =>
                {
                    successor.building = false;
                    VContainerSettings.CommitRootSuccessor(this, successor);
                }, container =>
                {
                    if (successor == null || !ReferenceEquals(successor.Container, container))
                    {
                        throw new ObjectDisposedException(nameof(LifetimeScope));
                    }
                });
            }
            catch (Exception buildException)
            {
                successor.building = false;
                try
                {
                    successor.Dispose();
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
                successorObject.SetActive(activate);
                AwakeWaitingChildren(successor);
            }
            catch (Exception exception)
            {
                // Ownership is committed. Keep the new scope available even if activation fails.
                errors.Add(exception);
            }
            return new SuccessorResult<TScope>(successor, errors.AsReadOnly());
        }
    }
}
