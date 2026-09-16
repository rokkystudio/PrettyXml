using System;
using System.IO;
using System.Text;

namespace PrettyXml
{
	/**
	 * Набор утилит для обработки XML/текста и безопасного сохранения файлов.
	 */
	public static class XmlTools
	{
		/**
		 * Определяет стиль переводов строк исходного файла (CRLF или LF),
		 * чтобы сохранить привычный стиль в результате.
		 *
		 * @param path Путь к файлу.
		 * @return Строка перевода строки: "\r\n" или "\n".
		 */
		public static string DetectNewLine(string path) {
			const int sampleSize = 64 * 1024;
			byte[] buffer = new byte[sampleSize];

			using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
				int read = fs.Read(buffer, 0, buffer.Length);
				for (int i = 0; i + 1 < read; i++) {
					if (buffer[i] == 0x0D && buffer[i + 1] == 0x0A) { // \r\n
						return "\r\n";
					}
				}
			}

			return "\n";
		}

		/**
		 * Делает замену "<tag/>" -> "<tag />" только внутри тегов
		 * (не в CDATA/комментариях/PI/DOCTYPE).
		 * Обычно XmlWriter и так пишет " />", но это принудительная гарантия.
		 *
		 * @param xml XML текст.
		 * @return XML текст с гарантированным пробелом перед "/>" у пустых элементов.
		 */
		public static string EnsureSpaceBeforeEmptyElementSlash(string xml) {
			StringBuilder sb = new StringBuilder(xml.Length + 16);

			bool inTag = false;
			bool inComment = false;
			bool inCdata = false;
			bool inPi = false;
			bool inDoctype = false;

			char quote = '\0';
			char doctypeQuote = '\0';
			int doctypeBracketDepth = 0;

			for (int i = 0; i < xml.Length; i++) {
				char c = xml[i];

				// CDATA
				if (inCdata) {
					AppendCdataChar(sb, xml, i, c, ref inCdata);
					continue;
				}

				// Комментарий
				if (inComment) {
					AppendCommentChar(sb, xml, i, c, ref inComment);
					continue;
				}

				// Processing Instruction
				if (inPi) {
					AppendPiChar(sb, xml, i, c, ref inPi);
					continue;
				}

				// DOCTYPE (с учётом внутреннего subset в квадратных скобках)
				if (inDoctype) {
					AppendDoctypeChar(sb, c, ref inDoctype, ref doctypeQuote, ref doctypeBracketDepth);
					continue;
				}

				// Вход в разные секции при встрече '<'
				if (!inTag && c == '<') {
					if (TryEnterSpecialSection(sb, xml, i, ref inCdata, ref inComment, ref inDoctype, ref inPi, ref doctypeQuote, ref doctypeBracketDepth)) {
						continue;
					}

					// Обычный тег
					inTag = true;
					quote = '\0';
					sb.Append(c);
					continue;
				}

				if (inTag) {
					if (TryHandleInTagChar(sb, xml, i, c, ref inTag, ref quote)) {
						continue;
					}

					sb.Append(c);
					continue;
				}

				sb.Append(c);
			}

			return sb.ToString();
		}

		/**
		 * Добавляет символ в выход и обновляет состояние "внутри CDATA".
		 *
		 * @param sb Выходной буфер.
		 * @param xml Исходный XML текст.
		 * @param i Текущая позиция.
		 * @param c Текущий символ.
		 * @param inCdata true если сейчас внутри CDATA.
		 */
		private static void AppendCdataChar(StringBuilder sb, string xml, int i, char c, ref bool inCdata)
		{
			sb.Append(c);

			if (c == '>' && IsEndMarker2(xml, i, ']', ']')) {
				inCdata = false;
			}
		}

		/**
		 * Добавляет символ в выход и обновляет состояние "внутри комментария".
		 *
		 * @param sb Выходной буфер.
		 * @param xml Исходный XML текст.
		 * @param i Текущая позиция.
		 * @param c Текущий символ.
		 * @param inComment true если сейчас внутри комментария.
		 */
		private static void AppendCommentChar(StringBuilder sb, string xml, int i, char c, ref bool inComment)
		{
			sb.Append(c);

			if (c == '>' && IsEndMarker2(xml, i, '-', '-')) {
				inComment = false;
			}
		}

		/**
		 * Добавляет символ в выход и обновляет состояние "внутри processing instruction".
		 *
		 * @param sb Выходной буфер.
		 * @param xml Исходный XML текст.
		 * @param i Текущая позиция.
		 * @param c Текущий символ.
		 * @param inPi true если сейчас внутри PI.
		 */
		private static void AppendPiChar(StringBuilder sb, string xml, int i, char c, ref bool inPi)
		{
			sb.Append(c);

			if (c == '>' && IsEndMarker1(xml, i, '?')) {
				inPi = false;
			}
		}

		/**
		 * Добавляет символ в выход и обновляет состояние "внутри DOCTYPE".
		 *
		 * @param sb Выходной буфер.
		 * @param c Текущий символ.
		 * @param inDoctype true если сейчас внутри DOCTYPE.
		 * @param doctypeQuote Активная кавычка внутри DOCTYPE (если есть).
		 * @param doctypeBracketDepth Глубина квадратных скобок внутреннего subset.
		 */
		private static void AppendDoctypeChar(StringBuilder sb, char c, ref bool inDoctype, ref char doctypeQuote, ref int doctypeBracketDepth)
		{
			sb.Append(c);

			if (doctypeQuote == '\0') {
				if (IsQuoteChar(c)) {
					doctypeQuote = c;
					return;
				}

				if (c == '[') {
					doctypeBracketDepth++;
					return;
				}

				if (c == ']' && doctypeBracketDepth > 0) {
					doctypeBracketDepth--;
					return;
				}

				if (c == '>' && doctypeBracketDepth == 0) {
					inDoctype = false;
				}
			} else {
				if (c == doctypeQuote) {
					doctypeQuote = '\0';
				}
			}
		}

		/**
		 * Обрабатывает вход в специальные секции при встрече '<' (CDATA/комментарий/DOCTYPE/PI).
		 * Если секция распознана, метод пишет текущий символ в выход и обновляет состояние.
		 *
		 * @param sb Выходной буфер.
		 * @param xml Исходный XML текст.
		 * @param i Текущая позиция (указывает на '<').
		 * @param inCdata true если сейчас внутри CDATA.
		 * @param inComment true если сейчас внутри комментария.
		 * @param inDoctype true если сейчас внутри DOCTYPE.
		 * @param inPi true если сейчас внутри PI.
		 * @param doctypeQuote Активная кавычка внутри DOCTYPE (если есть).
		 * @param doctypeBracketDepth Глубина квадратных скобок внутреннего subset.
		 * @return true если началась специальная секция и символ обработан, иначе false.
		 */
		private static bool TryEnterSpecialSection(StringBuilder sb, string xml, int i, ref bool inCdata, ref bool inComment, ref bool inDoctype, ref bool inPi, ref char doctypeQuote, ref int doctypeBracketDepth)
		{
			// CDATA
			if (StartsWithAt(xml, i, "<![CDATA[")) {
				inCdata = true;
				sb.Append(xml[i]);
				return true;
			}

			// Комментарий
			if (StartsWithAt(xml, i, "<!--")) {
				inComment = true;
				sb.Append(xml[i]);
				return true;
			}

			// DOCTYPE
			if (StartsWithAtIgnoreCase(xml, i, "<!DOCTYPE")) {
				inDoctype = true;
				doctypeBracketDepth = 0;
				doctypeQuote = '\0';
				sb.Append(xml[i]);
				return true;
			}

			// PI
			if (i + 1 < xml.Length && xml[i + 1] == '?') {
				inPi = true;
				sb.Append(xml[i]);
				return true;
			}

			return false;
		}

		/**
		 * Обрабатывает символ внутри обычного тега: учитывает кавычки атрибутов,
		 * закрытие тега и случай пустого элемента "/>" (вставляя пробел перед "/>").
		 *
		 * @param sb Выходной буфер.
		 * @param xml Исходный XML текст.
		 * @param i Текущая позиция.
		 * @param c Текущий символ.
		 * @param inTag true если сейчас внутри тега.
		 * @param quote Активная кавычка внутри тега (если есть).
		 * @return true если символ обработан (уже записан в выход/изменил состояние и нужно continue), иначе false.
		 */
		private static bool TryHandleInTagChar(StringBuilder sb, string xml, int i, char c, ref bool inTag, ref char quote)
		{
			// Кавычки внутри тега (атрибуты)
			if (quote == '\0')
			{
				if (IsQuoteChar(c)) {
					quote = c;
					sb.Append(c);
					return true;
				}

				// Пустой элемент "/>"
				if (c == '/' && i + 1 < xml.Length && xml[i + 1] == '>') {
					AppendSpaceIfNeeded(sb);
					sb.Append('/');
					return true;
				}

				// Конец тега
				if (c == '>') {
					inTag = false;
					sb.Append(c);
					return true;
				}
			} else {
				if (c == quote) {
					quote = '\0';
				}
			}

			return false;
		}

		/**
		 * Добавляет пробел в выход, если предыдущий символ не является whitespace.
		 *
		 * @param sb Выходной буфер.
		 */
		private static void AppendSpaceIfNeeded(StringBuilder sb) {
			if (sb.Length > 0 && !char.IsWhiteSpace(sb[sb.Length - 1])) {
				sb.Append(' ');
			}
		}

		/**
		 * Проверяет, является ли символ кавычкой (для атрибутов/строк XML).
		 *
		 * @param c Символ.
		 * @return true если символ это '"' или '\''.
		 */
		private static bool IsQuoteChar(char c) {
			return c == '"' || c == '\'';
		}

		/**
		 * Проверяет маркер конца секции вида "XY>" (когда текущий символ '>' и два предыдущих совпадают).
		 *
		 * @param xml Исходный XML текст.
		 * @param i Текущая позиция (указывает на '>').
		 * @param prev1 Ожидаемый символ на позиции i-1.
		 * @param prev2 Ожидаемый символ на позиции i-2.
		 * @return true если маркер совпал, иначе false.
		 */
		private static bool IsEndMarker2(string xml, int i, char prev1, char prev2) {
			return i >= 2 && xml[i - 1] == prev1 && xml[i - 2] == prev2;
		}

		/**
		 * Проверяет маркер конца секции вида "X>" (когда текущий символ '>' и предыдущий совпал).
		 *
		 * @param xml Исходный XML текст.
		 * @param i Текущая позиция (указывает на '>').
		 * @param prev1 Ожидаемый символ на позиции i-1.
		 * @return true если маркер совпал, иначе false.
		 */
		private static bool IsEndMarker1(string xml, int i, char prev1) {
			return i >= 1 && xml[i - 1] == prev1;
		}

		/**
		 * Сохраняет результат поверх исходного файла безопасным способом:
		 * пишет во временный файл, затем копирует поверх исходного с overwrite=true.
		 *
		 * @param inputPath Путь к исходному файлу.
		 * @param content Новый контент.
		 */
		public static void SaveInPlaceSafely(string inputPath, string content)
		{
			string dir = Path.GetDirectoryName(inputPath);
			if (string.IsNullOrEmpty(dir)) {
				dir = ".";
			}

			string fileName = Path.GetFileName(inputPath);
			string tempPath = Path.Combine(dir, fileName + ".prettyxml.tmp");

			// UTF-8 без BOM
			UTF8Encoding utf8NoBom = new UTF8Encoding(false);

			File.WriteAllText(tempPath, content, utf8NoBom);

			// Копируем поверх (если копирование не удалось — исходник остаётся на месте)
			File.Copy(tempPath, inputPath, true);

			// Убираем временный файл
			try {
				File.Delete(tempPath);
			}
			catch {
				// Не критично: основная операция уже завершена.
			}
		}

		/**
		 * Проверка подстроки в позиции i (case-sensitive).
		 *
		 * @param s Исходная строка.
		 * @param i Позиция в строке.
		 * @param prefix Префикс, который ожидается.
		 * @return true если в позиции i действительно находится prefix, иначе false.
		 */
		private static bool StartsWithAt(string s, int i, string prefix)
		{
			if (i + prefix.Length > s.Length) {
				return false;
			}

			for (int k = 0; k < prefix.Length; k++) {
				if (s[i + k] != prefix[k]) {
					return false;
				}
			}

			return true;
		}

		/**
		 * Проверка подстроки в позиции i (case-insensitive ASCII, достаточно для DOCTYPE).
		 *
		 * @param s Исходная строка.
		 * @param i Позиция в строке.
		 * @param prefix Префикс, который ожидается.
		 * @return true если в позиции i находится prefix (без учёта регистра ASCII), иначе false.
		 */
		private static bool StartsWithAtIgnoreCase(string s, int i, string prefix)
		{
			if (i + prefix.Length > s.Length) {
				return false;
			}

			for (int k = 0; k < prefix.Length; k++) {
				char a = s[i + k];
				char b = prefix[k];

				if (a == b) {
					continue;
				}

				// ASCII-only case fold
				if (a >= 'a' && a <= 'z') {
					a = (char)(a - 32);
				}

				if (b >= 'a' && b <= 'z') {
					b = (char)(b - 32);
				}

				if (a != b) {
					return false;
				}
			}

			return true;
		}
	}
}
