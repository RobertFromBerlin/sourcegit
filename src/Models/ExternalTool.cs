using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace SourceGit.Models
{
    public class ExternalTool
    {
        public class LaunchOption
        {
            public string Title { get; set; }
            public string Args { get; set; }

            public LaunchOption(string title, string args)
            {
                Title = title;
                Args = args;
            }
        }

        public string Name { get; }
        public string ExecFile { get; }
        public Bitmap IconImage { get; }
        public bool SupportOpenFolder { get; }
        public bool IsDefault { get; init; }

        public ExternalTool(string name, string icon, string execFile, Func<string, List<LaunchOption>> optionsGenerator, bool supportOpenFolder, Func<string, int, string> gotoLineArgsGenerator = null)
        {
            Name = name;
            ExecFile = execFile;
            SupportOpenFolder = supportOpenFolder;

            _optionsGenerator = optionsGenerator;
            _gotoLineArgsGenerator = gotoLineArgsGenerator;

            try
            {
                var asset = AssetLoader.Open(new Uri($"avares://SourceGit/Resources/Images/ExternalToolIcons/{icon}.png",
                    UriKind.RelativeOrAbsolute));
                IconImage = new Bitmap(asset);
            }
            catch
            {
                // ignore
            }
        }

        public List<LaunchOption> MakeLaunchOptions(string repo)
        {
            return _optionsGenerator?.Invoke(repo);
        }

        public void Launch(string args)
        {
            if (File.Exists(ExecFile))
            {
                Process.Start(new ProcessStartInfo()
                {
                    FileName = ExecFile,
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
            }
        }

        public void LaunchAtLine(string file, int line)
        {
            if (_gotoLineArgsGenerator != null && line > 0)
                Launch(_gotoLineArgsGenerator(file, line));
            else
                Launch(file.Quoted());
        }

        private Func<string, List<LaunchOption>> _optionsGenerator = null;
        private Func<string, int, string> _gotoLineArgsGenerator = null;
    }

    public class VisualStudioInstance
    {
        [JsonPropertyName("displayName")]
        public string DisplayName { get; set; } = string.Empty;

        [JsonPropertyName("productPath")]
        public string ProductPath { get; set; } = string.Empty;

        [JsonPropertyName("isPrerelease")]
        public bool IsPrerelease { get; set; } = false;
    }

    public class JetBrainsState
    {
        [JsonPropertyName("tools")]
        public List<JetBrainsTool> Tools { get; set; } = new List<JetBrainsTool>();
    }

    public class JetBrainsTool
    {
        [JsonPropertyName("productCode")]
        public string ProductCode { get; set; }
        [JsonPropertyName("displayName")]
        public string DisplayName { get; set; }
        [JsonPropertyName("displayVersion")]
        public string DisplayVersion { get; set; }
        [JsonPropertyName("installLocation")]
        public string InstallLocation { get; set; }
        [JsonPropertyName("launchCommand")]
        public string LaunchCommand { get; set; }
    }

    public class ExternalToolCustomization
    {
        [JsonPropertyName("tools")]
        public Dictionary<string, string> Tools { get; set; } = new Dictionary<string, string>();
        [JsonPropertyName("default")]
        public string Default { get; set; } = string.Empty;
        [JsonPropertyName("excludes")]
        public List<string> Excludes { get; set; } = new List<string>();
    }

    public class ExternalToolsFinder
    {
        public List<ExternalTool> Tools
        {
            get;
            private set;
        } = new List<ExternalTool>();

        public ExternalToolsFinder()
        {
            var customPathsConfig = Path.Combine(Native.OS.BasicDirectories.ConfigDir, "external_editors.json");
            try
            {
                if (File.Exists(customPathsConfig))
                {
                    using var stream = File.OpenRead(customPathsConfig);
                    _customization = JsonSerializer.Deserialize(stream, JsonCodeGen.Default.ExternalToolCustomization);
                }
            }
            catch
            {
                // Ignore
            }

            _customization ??= new ExternalToolCustomization();
        }

        public void TryAdd(string name, string icon, Func<string> finder, Func<string, List<ExternalTool.LaunchOption>> optionsGenerator = null, bool supportOpenFolder = true, Func<string, int, string> gotoLineArgsGenerator = null)
        {
            if (_customization.Excludes.Contains(name))
                return;

            if (_customization.Tools.TryGetValue(name, out var customPath) && File.Exists(customPath))
            {
                Tools.Add(new ExternalTool(name, icon, customPath, optionsGenerator, supportOpenFolder, gotoLineArgsGenerator) { IsDefault = IsDefault(name) });
            }
            else
            {
                var path = finder();
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    Tools.Add(new ExternalTool(name, icon, path, optionsGenerator, supportOpenFolder, gotoLineArgsGenerator) { IsDefault = IsDefault(name) });
            }
        }

        public void VSCode(Func<string> platformFinder)
        {
            TryAdd("Visual Studio Code", "vscode", platformFinder, GenerateVSCodeLaunchOptions, true, GenerateVSCodeGotoLineArgs);
        }

        public void VSCodeInsiders(Func<string> platformFinder)
        {
            TryAdd("Visual Studio Code - Insiders", "vscode_insiders", platformFinder, GenerateVSCodeLaunchOptions, true, GenerateVSCodeGotoLineArgs);
        }

        public void VSCodium(Func<string> platformFinder)
        {
            TryAdd("VSCodium", "codium", platformFinder, GenerateVSCodeLaunchOptions, true, GenerateVSCodeGotoLineArgs);
        }

        public void SublimeText(Func<string> platformFinder)
        {
            TryAdd("Sublime Text", "sublime_text", platformFinder, null, true, GenerateFileColonLineArgs);
        }

        public void Zed(Func<string> platformFinder)
        {
            TryAdd("Zed", "zed", platformFinder, null, true, GenerateFileColonLineArgs);
        }

        public void Cursor(Func<string> platformFinder)
        {
            TryAdd("Cursor", "cursor", platformFinder, null, true, GenerateVSCodeGotoLineArgs);
        }

        public void FindJetBrainsFromToolbox(Func<string> platformFinder)
        {
            var supported = new List<string> { "AI", "CL", "DB", "DL", "DS", "GO", "IC", "IU", "JB", "PC", "PS", "PY", "QA", "QD", "RD", "RM", "RR", "WRS", "WS" };
            var state = Path.Combine(platformFinder(), "state.json");
            if (File.Exists(state))
            {
                try
                {
                    using var stream = File.OpenRead(state);
                    var stateData = JsonSerializer.Deserialize(stream, JsonCodeGen.Default.JetBrainsState);
                    foreach (var tool in stateData.Tools)
                    {
                        if (!supported.Contains(tool.ProductCode))
                            continue;

                        var name = $"{tool.DisplayName} {tool.DisplayVersion}";
                        Tools.Add(new ExternalTool(
                            name,
                            $"JetBrains/{tool.ProductCode}",
                            Path.Combine(tool.InstallLocation, tool.LaunchCommand),
                            null,
                            true,
                            GenerateJetBrainsGotoLineArgs)
                        {
                            IsDefault = IsDefault(name)
                        });
                    }
                }
                catch
                {
                    // Ignore exceptions.
                }
            }
        }

        private bool IsDefault(string name)
        {
            return name.Equals(_customization.Default, StringComparison.OrdinalIgnoreCase);
        }

        private List<ExternalTool.LaunchOption> GenerateVSCodeLaunchOptions(string path)
        {
            var root = new DirectoryInfo(path);
            if (!root.Exists)
                return null;

            var options = new List<ExternalTool.LaunchOption>();
            var prefixLen = root.FullName.Length;
            root.WalkFiles(f =>
            {
                if (f.EndsWith(".code-workspace", StringComparison.OrdinalIgnoreCase))
                {
                    var display = f.Substring(prefixLen).TrimStart(Path.DirectorySeparatorChar);
                    options.Add(new(display, f.Quoted()));
                }
            }, 2);
            return options;
        }

        private static string GenerateVSCodeGotoLineArgs(string file, int line)
        {
            return $"--goto {$"{file}:{line}".Quoted()}";
        }

        private static string GenerateFileColonLineArgs(string file, int line)
        {
            return $"{file}:{line}".Quoted();
        }

        private static string GenerateJetBrainsGotoLineArgs(string file, int line)
        {
            return $"--line {line} {file.Quoted()}";
        }

        private ExternalToolCustomization _customization = null;
    }
}
