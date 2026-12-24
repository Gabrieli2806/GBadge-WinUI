global using GBadge.Windows.Models;
global using GBadge.Windows.Services.Badge;
global using GBadge.Windows.Services.Preview;
global using GBadge.Windows.Services.Rendering;
global using System.Text.Json.Serialization;
global using Xunit;

// The fonts and the image import are Windows only, and so are these tests.
[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]
