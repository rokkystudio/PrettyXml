using System;

namespace PrettyXml
{
	internal static class Program
	{
		/**
		 * Точка входа консольной утилиты PrettyXml.
		 * Принимает путь к XML файлу и перезаписывает его улучшенной версией.
		 *
		 * @param args Аргументы командной строки. Ожидается один аргумент: путь к XML файлу.
		 * @return 0 при успехе, иначе код ошибки.
		 */
		private static int Main(string[] args)
		{
			if (args == null || args.Length != 1 || args[0] == "-h" || args[0] == "--help") {
				PrintUsage();
				return 1;
			}

			string inputPath = args[0];

			try {
				XmlProc.ProcessFileInPlace(inputPath);
				Console.WriteLine("OK");
				return 0;
			}
			catch (XmlProcException ex) {
				Console.Error.WriteLine(ex.Message);
				return ex.ExitCode;
			}
			catch (Exception ex) {
				Console.Error.WriteLine("Ошибка: " + ex.Message);
				return 10;
			}
		}

		/**
		 * Печатает справку по использованию.
		 */
		private static void PrintUsage() {
			Console.WriteLine("PrettyXml - форматирование XML файла (.NET Framework 4.5)");
			Console.WriteLine();
			Console.WriteLine("Использование:");
			Console.WriteLine("  PrettyXml <путь_к_xml_файлу>");
			Console.WriteLine();
		}
	}
}
