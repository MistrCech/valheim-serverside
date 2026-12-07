using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Valheim_Serverside
{
	/*
		The plugin's own files are written whole: to "<file>.tmp" first, which then takes the file's place in one step
		(File.Replace: a rename on Linux, ReplaceFile on Windows), so a reader, or the server itself after a crash, finds
		the old file or the new one and never half of one or none.
	*/
	public static class Files
	{
		public static void WriteAllLines(string path, IEnumerable<string> lines)
		{
			string temporary = path + ".tmp";
			File.WriteAllLines(temporary, lines);
			Replace(temporary, path);
		}

		public static void Replace(string temporary, string path)
		{
			for (int attempt = 0; ; attempt++)
			{
				try
				{
					if (File.Exists(path))
					{
						File.Replace(temporary, path, null);
					}
					else
					{
						File.Move(temporary, path);
					}
					return;
				}
				catch (IOException)
				{
					// Something has the old file open (a web server or a backup on Windows): once more, then the caller's next save.
					if (attempt >= 2)
					{
						throw;
					}
					Thread.Sleep(100);
				}
			}
		}
	}
}
