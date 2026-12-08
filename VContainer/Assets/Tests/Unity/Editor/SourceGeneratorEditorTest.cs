using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using VContainer.Editor;

namespace VContainer.Tests.Unity
{
    public class SourceGeneratorEditorTest
    {
        [Test]
        public void PackagedGeneratorIsConfiguredForCompilationOnly()
        {
            Assert.DoesNotThrow(VContainerSourceGeneratorEditor.Validate);
        }

        [Test]
        public void LegacyCopyReportsItsLocation()
        {
            const string folder = "Assets/VContainerGeneratorTest";
            const string duplicate = folder + "/VContainer.SourceGenerator.Roslyn3.dll";
            if (AssetDatabase.IsValidFolder(folder))
            {
                Assert.Ignore("The test folder already exists.");
            }
            var source = AssetDatabase.GetAllAssetPaths().Single(path => path.EndsWith("/CodeGen/VContainer.SourceGenerator.dll"));
            AssetDatabase.CreateFolder("Assets", "VContainerGeneratorTest");
            try
            {
                Assert.That(AssetDatabase.CopyAsset(source, duplicate), Is.True);
                var exception = Assert.Throws<InvalidOperationException>(VContainerSourceGeneratorEditor.Validate);
                Assert.That(exception.Message, Does.Contain(duplicate));
                Assert.That(AssetDatabase.LoadMainAssetAtPath(duplicate), Is.Not.Null);
            }
            finally
            {
                AssetDatabase.DeleteAsset(folder);
            }
        }
    }
}
