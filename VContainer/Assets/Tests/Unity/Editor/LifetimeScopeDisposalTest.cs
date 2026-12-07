using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VContainer.Unity;

namespace VContainer.Tests.Editor
{
    public class LifetimeScopeDisposalTest
    {
        [Test]
        public void ReentrantParentDisposalDestroysGameObjectAfterAllCleanup()
        {
            var order = new List<string>();
            var gameObject = new GameObject("Disposal test");
            gameObject.SetActive(false);
            var parent = gameObject.AddComponent<LifetimeScope>();
            parent.autoRun = false;
            try
            {
                using (LifetimeScope.Enqueue(builder => builder.RegisterDisposeCallback(_ =>
                {
                    Assert.That(parent != null, Is.True);
                    order.Add("parent");
                })))
                {
                    parent.Build();
                }
                var child = parent.CreateChild(builder =>
                {
                    builder.RegisterDisposeCallback(_ => parent.Dispose());
                    builder.RegisterDisposeCallback(_ =>
                    {
                        Assert.That(parent != null, Is.True);
                        order.Add("child");
                    });
                });
                child.Build();

                child.DisposeCore();

                Assert.That(order, Is.EqualTo(new[] { "child", "parent" }));
                Assert.That(parent == null, Is.True);
                Assert.That(child == null, Is.True);
            }
            finally
            {
                if (gameObject != null)
                {
                    Object.DestroyImmediate(gameObject);
                }
            }
        }
    }
}
