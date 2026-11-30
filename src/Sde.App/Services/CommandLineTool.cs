namespace Sde.App.Services;

/// <summary>Where the <c>sde</c> command line program sits inside SDE.app, and the Terminal line that links it onto the PATH.</summary>
public static class CommandLineTool
{
	private const string Marker = ".app/Contents/MacOS/";

	/// <summary>The bundled <c>sde</c> program for SDE's own program path, or null when SDE is not running from an app bundle.</summary>
	public static string BundledPath(string programPath)
	{
		int at = programPath?.LastIndexOf(Marker, StringComparison.Ordinal) ?? -1;
		return at < 0 ? null : programPath[..(at + ".app".Length)] + "/Contents/Resources/bin/sde";
	}

	/// <summary>The line to run in Terminal, or null when SDE is not running from an app bundle.</summary>
	public static string InstallCommand(string programPath)
	{
		string tool = BundledPath(programPath);
		return tool == null ? null : $"sudo mkdir -p /usr/local/bin && sudo ln -sf '{tool.Replace("'", "'\\''")}' /usr/local/bin/sde";
	}
}
