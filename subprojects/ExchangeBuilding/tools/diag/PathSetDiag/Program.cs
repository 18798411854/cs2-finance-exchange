// Diagnostic harness for ModPostProcessor's PathSet.
//
// ModPostProcessor wraps every unexpected exception in
//   new ModPostProcessorException("Error while initializing paths", inner)
// and only prints the outer Message, so the real cause is invisible on the console.
//
// This harness loads ModPostProcessor.dll by reflection, constructs
// ModPostProcessor.PostProcessOptions with the Unity project path, then calls
// PathSet's constructor directly and prints the FULL exception chain
// (InnerException included). It never runs the post processor itself, so it cannot
// modify the mod output.
//
// Usage:
//   dotnet run --project tools\diag\PathSetDiag -- <unityProjectPath> <ModPostProcessor.dll>

using System;
using System.Reflection;

namespace PathSetDiag
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            string unityProject = args.Length > 0 ? args[0] : string.Empty;
            string assemblyPath = args.Length > 1
                ? args[1]
                : @"D:\SteamLibrary\steamapps\common\Cities Skylines II\Cities2_Data\Content\Game\.ModdingToolchain\ModPostProcessor\ModPostProcessor.dll";

            Console.WriteLine("unity project : " + unityProject);
            Console.WriteLine("assembly      : " + assemblyPath);

            try
            {
            // 1) 先验证 PathSet 内部那两处 Registry.GetValue 到底返回什么
            //    （这个 ctor 对返回 null 直接 .ToString()，NRE 就这么来的）
            Console.WriteLine("");
            Console.WriteLine("=== registry probe (exactly what PathSet reads) ===");
            string version = Environment.GetEnvironmentVariable("CSII_UNITYVERSION", EnvironmentVariableTarget.User);
            Console.WriteLine("  version       = " + (version == null ? "<null>" : version));
            string fallback = @"C:\Program Files\Unity\Hub\Editor\" + version;
            foreach (string hive in new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\Unity Technologies\Installer\Unity ", @"HKEY_CURRENT_USER\SOFTWARE\Unity Technologies\Installer\Unity " })
            {
                string key = hive + version;
                object hklm = Microsoft.Win32.Registry.GetValue(key, "Location x64", fallback);
                Console.WriteLine("  " + key);
                Console.WriteLine("      -> " + (hklm == null ? "<NULL -> NRE when .ToString()>" : hklm.ToString()));
            }
            Console.WriteLine("");
                Assembly assembly = Assembly.LoadFrom(assemblyPath);

                Type optionsType = assembly.GetType("ModPostProcessor.PostProcessOptions", true);
                Console.WriteLine("options type  : " + optionsType.FullName);

                object options = Activator.CreateInstance(optionsType);
                PropertyInfo unityProperty = optionsType.GetProperty("UnityProjectPath");
                if (unityProperty == null)
                {
                    Console.WriteLine("FAIL: PostProcessOptions has no UnityProjectPath property");
                    DumpProperties(optionsType);
                    return 2;
                }

                unityProperty.SetValue(options, unityProject);

                Type pathSetType = assembly.GetType("ModPostProcessor.PathSet", true);
                ConstructorInfo constructor = pathSetType.GetConstructor(new[] { optionsType });
                if (constructor == null)
                {
                    Console.WriteLine("FAIL: PathSet has no (PostProcessOptions) constructor");
                    return 3;
                }

                try
                {
                    constructor.Invoke(new object[] { options });
                    Console.WriteLine("RESULT: PathSet constructed OK (no exception)");

                    object instance = constructor.Invoke(new object[] { options });
                    DumpProperty(pathSetType, instance, "Unity_Dir");
                    DumpProperty(pathSetType, instance, "UMP_ResourceDir");
                    DumpProperty(pathSetType, instance, "UMP_PackageCacheDir");
                    DumpProperty(pathSetType, instance, "UMP_PackageLocalCacheDir");
                    DumpProperty(pathSetType, instance, "BurstPackageDir");
                    DumpProperty(pathSetType, instance, "MonoCecilPackageDir");
                    DumpProperty(pathSetType, instance, "EntitiesPackageDir");
                    DumpProperty(pathSetType, instance, "CollectionsPackageDir");
                    DumpProperty(pathSetType, instance, "COrePackageDir");
                    return 0;
                }
                catch (TargetInvocationException wrapper)
                {
                    Console.WriteLine("");
                    Console.WriteLine("RESULT: PathSet threw. Full chain below.");
                    Console.WriteLine("--------------------------------------------------");
                    Exception inner = wrapper.InnerException;
                    if (inner == null)
                    {
                        Console.WriteLine(wrapper.ToString());
                    }
                    else
                    {
                        Console.WriteLine(inner.ToString());
                    }

                    Console.WriteLine("--------------------------------------------------");
                    return 1;
                }
            }
            catch (Exception exception)
            {
                Console.WriteLine("HARNESS FAILED: " + exception);
                return 4;
            }
        }

        private static void DumpProperty(Type type, object instance, string name)
        {
            try
            {
                PropertyInfo property = type.GetProperty(name);
                if (property == null)
                {
                    Console.WriteLine("  " + name + " = <no such property>");
                    return;
                }

                object value = property.GetValue(instance);
                string text = value == null ? "<null>" : value.ToString();
                Console.WriteLine("  " + name + " = " + text);
            }
            catch (Exception exception)
            {
                Console.WriteLine("  " + name + " = <threw " + exception.GetType().Name + ">");
            }
        }

        private static void DumpProperties(Type type)
        {
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Console.WriteLine("  prop: " + property.PropertyType.Name + " " + property.Name);
            }
        }
    }
}
