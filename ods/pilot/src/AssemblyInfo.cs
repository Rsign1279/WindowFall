using System.Reflection;
using System.Runtime.Versioning;

[assembly: AssemblyTitle("WindowFall Pilot")]
[assembly: AssemblyProduct("WindowFall Pilot")]
[assembly: AssemblyVersion("1.0.0.0")]
// Without this, Windows runs the app with .NET 4.0 behaviour: blurry on scaled screens and old TLS.
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
