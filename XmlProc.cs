using System;
using System.IO;
using System.Text;
using System.Xml;

namespace PrettyXml
{
	/**
	 * Исключение уровня утилиты PrettyXml с кодом возврата процесса.
	 */
	public sealed class XmlProcException : Exception
	{
		/**
		 * Код возврата (exit code) для консольного приложения.
		 */
		public int ExitCode { get; private set; }

		/**
		 * Создаёт исключение обработки XML.
		 *
		 * @param message Сообщение об ошибке.
		 * @param exitCode Код возврата приложения.
		 */
		public XmlProcException(string message, int exitCode) : base(message) {
			ExitCode = exitCode;
		}

		/**
		 * Создаёт исключение обработки XML с вложенным исключением.
		 *
		 * @param message Сообщение об ошибке.
		 * @param exitCode Код возврата приложения.
		 * @param innerException Вложенное исключение.
		 */
		public XmlProcException(string message, int exitCode, Exception innerException) : base(message, innerException) {
			ExitCode = exitCode;
		}
	}

	/**
	 * Обработчик XML: форматирование с отступами 4 пробела, переносы строк,
	 * принудительное сворачивание пустых тегов в вид "<tag ... />" (с пробелом перед "/>"),
	 * и гарантия заголовка "<?xml version="1.0" encoding="UTF-8"?>".
	 */
	public static class XmlProc
	{
		/**
		 * Обрабатывает XML файл и сохраняет результат поверх исходного файла (при отсутствии ошибок).
		 *
		 * @param inputPath Путь к XML файлу.
		 */
		public static void ProcessFileInPlace(string inputPath) {
			if (string.IsNullOrWhiteSpace(inputPath)) {
				throw new XmlProcException("Ошибка: не задан путь к файлу.", 2);
			}

			if (!File.Exists(inputPath)) {
				throw new XmlProcException("Ошибка: файл не найден: " + inputPath, 2);
			}

			string newLine = XmlTools.DetectNewLine(inputPath);

			string pretty;
			try {
				pretty = ReformatXmlFromFile(inputPath, newLine);
				pretty = XmlTools.EnsureSpaceBeforeEmptyElementSlash(pretty);

				// Гарантируем перевод строки в конце файла
				if (!pretty.EndsWith(newLine, StringComparison.Ordinal)) {
					pretty += newLine;
				}
			}
			catch (XmlException ex) {
				throw new XmlProcException("Ошибка XML: " + ex.Message, 3, ex);
			}
			catch (UnauthorizedAccessException ex) {
				throw new XmlProcException("Ошибка доступа: " + ex.Message, 4, ex);
			}
			catch (IOException ex) {
				throw new XmlProcException("Ошибка ввода/вывода: " + ex.Message, 5, ex);
			}
			catch (Exception ex) {
				throw new XmlProcException("Ошибка форматирования: " + ex.Message, 6, ex);
			}

			try {
				XmlTools.SaveInPlaceSafely(inputPath, pretty);
			}
			catch (UnauthorizedAccessException ex) {
				throw new XmlProcException("Ошибка доступа: " + ex.Message, 4, ex);
			}
			catch (IOException ex) {
				throw new XmlProcException("Ошибка ввода/вывода: " + ex.Message, 5, ex);
			}
		}

		/**
		 * Переформатирует XML из файла в строку через потоковую перегонку XmlReader -> XmlWriter.
		 * Это гарантирует, что пустые элементы вида "<a></a>" станут "<a />".
		 *
		 * @param path Путь к исходному XML.
		 * @param newLine Строка перевода строки ("\r\n" или "\n").
		 * @return Отформатированный XML текст с заголовком UTF-8.
		 */
		private static string ReformatXmlFromFile(string path, string newLine) {
			XmlReaderSettings readerSettings = new XmlReaderSettings {
				DtdProcessing = DtdProcessing.Parse,
				XmlResolver = null,                 // не подтягиваем внешние DTD/ресурсы
				IgnoreWhitespace = true,            // выкидываем форматирующие пробелы/переносы из исходника
				IgnoreComments = false,
				IgnoreProcessingInstructions = false
			};

			XmlWriterSettings writerSettings = new XmlWriterSettings {
				Indent = true,
				IndentChars = "    ",
				NewLineChars = newLine,
				NewLineHandling = NewLineHandling.Replace,
				OmitXmlDeclaration = true
			};

			StringBuilder sb = new StringBuilder();
			using (StringWriter sw = new StringWriter(sb)) {
				sw.NewLine = newLine;

				// Заголовок строго как требуется
				sw.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
				sw.Write(newLine);

				using (XmlWriter xw = XmlWriter.Create(sw, writerSettings))
				using (XmlReader xr = XmlReader.Create(path, readerSettings)) {
					while (xr.Read()) {
						switch (xr.NodeType) {
							case XmlNodeType.Element: {
									xw.WriteStartElement(xr.Prefix, xr.LocalName, xr.NamespaceURI);

									if (xr.HasAttributes) {
										while (xr.MoveToNextAttribute()) {
											xw.WriteAttributeString(xr.Prefix, xr.LocalName, xr.NamespaceURI, xr.Value);
										}
										xr.MoveToElement();
									}

									// Важно: даже если в исходнике было "<a></a>",
									// то при событии EndElement, если внутрь ничего не писалось,
									// WriteEndElement() сделает "<a />".
									if (xr.IsEmptyElement) {
										xw.WriteEndElement();
									}

									break;
								}

							case XmlNodeType.EndElement: {
									xw.WriteEndElement();
									break;
								}

							case XmlNodeType.Text: {
									xw.WriteString(xr.Value);
									break;
								}

							case XmlNodeType.CDATA: {
									xw.WriteCData(xr.Value);
									break;
								}

							case XmlNodeType.Comment: {
									xw.WriteComment(xr.Value);
									break;
								}

							case XmlNodeType.ProcessingInstruction: {
									xw.WriteProcessingInstruction(xr.Name, xr.Value);
									break;
								}

							case XmlNodeType.DocumentType: {
									string pubId = xr.GetAttribute("PUBLIC");
									string sysId = xr.GetAttribute("SYSTEM");
									xw.WriteDocType(xr.Name, pubId, sysId, xr.Value);
									break;
								}

							case XmlNodeType.EntityReference: {
									xw.WriteEntityRef(xr.Name);
									break;
								}

							case XmlNodeType.Whitespace:
							case XmlNodeType.SignificantWhitespace: {
									// В исходнике whitespace мы игнорируем, а форматирование делает XmlWriter.
									break;
								}

							case XmlNodeType.XmlDeclaration: {
									// Заголовок всегда пишем сами выше.
									break;
								}

							default: {
									// Остальные редкие типы узлов не ожидаются для типичного входа.
									break;
								}
						}
					}
				}
			}

			return sb.ToString();
		}
	}
}
