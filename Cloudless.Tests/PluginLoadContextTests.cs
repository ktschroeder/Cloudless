using System.Reflection;
using System.Runtime.Loader;
using Cloudless.PluginBase;
using Xunit;

namespace Cloudless.Tests;

public sealed class PluginLoadContextTests
{
    [Fact]
    public void LoadFromAssemblyName_UsesDefaultContextForSharedPluginContract()
    {
        var context = new PluginLoadContext(typeof(PluginLoadContextTests).Assembly.Location);

        Assembly loadedAssembly = context.LoadFromAssemblyName(typeof(IPlugin).Assembly.GetName());

        Assert.Same(typeof(IPlugin).Assembly, loadedAssembly);
        Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(loadedAssembly));
    }

    [Fact]
    public void LoadFromAssemblyName_FallsBackToDefaultContextForFrameworkAssemblies()
    {
        var context = new PluginLoadContext(typeof(PluginLoadContextTests).Assembly.Location);
        Assembly frameworkAssembly = typeof(System.Text.StringBuilder).Assembly;

        Assembly loadedAssembly = context.LoadFromAssemblyName(frameworkAssembly.GetName());

        Assert.Same(frameworkAssembly, loadedAssembly);
        Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(loadedAssembly));
    }
}
