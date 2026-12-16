using B.Explorer.Core;
using System;
using System.Text;

namespace B.Explorer.Tests
{
    static partial class Cases
    {
        public static void Preview_ByName_TextPictureOrUnknown()
        {
            T.True(PreviewRules.ByName("leia.TXT") == PreviewRules.Kind.Text, "txt");
            T.True(PreviewRules.ByName("Program.cs") == PreviewRules.Kind.Text, "código");
            T.True(PreviewRules.ByName("foto.JPG") == PreviewRules.Kind.Picture, "foto");
            T.True(PreviewRules.ByName("filme.mkv") == PreviewRules.Kind.Picture, "vídeo");
            T.True(PreviewRules.ByName("relatorio.pdf") == PreviewRules.Kind.Picture, "pdf");
            T.True(PreviewRules.ByName("Makefile") == null, "sem extensão: olha o começo");
            T.True(PreviewRules.ByName("dados.xyz") == null, "desconhecida: olha o começo");
            T.True(PreviewRules.ByName(null) == null, "sem nome");
        }

        public static void Preview_LooksText_RejectsBinary()
        {
            byte[] text = Encoding.UTF8.GetBytes("linha 1\r\nlinha 2\tcom tab\n");
            T.True(PreviewRules.LooksText(text, text.Length), "texto");
            T.True(PreviewRules.LooksText(new byte[0], 0), "vazio conta como texto");
            T.True(!PreviewRules.LooksText(new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03 }, 5), "executável (byte zero)");
            byte[] utf16 = new byte[] { 0xFF, 0xFE, 0x41, 0x00, 0x42, 0x00 };
            T.True(PreviewRules.LooksText(utf16, utf16.Length), "UTF-16 com marca");
            var noisy = new byte[200];
            for (int i = 0; i < noisy.Length; i++) noisy[i] = (byte)(i % 3 == 0 ? 1 : 'a');
            T.True(!PreviewRules.LooksText(noisy, noisy.Length), "muitos controles");
        }

        public static void Preview_Decode_EncodingsAndCut()
        {
            T.Eq("ção\r\nfim", PreviewRules.Decode(Encoding.UTF8.GetBytes("ção\nfim"), Encoding.UTF8.GetByteCount("ção\nfim"), false), "UTF-8 sem marca, quebra \\n vira \\r\\n");
            byte[] bom = new byte[] { 0xEF, 0xBB, 0xBF, (byte)'o', (byte)'k' };
            T.Eq("ok", PreviewRules.Decode(bom, bom.Length, false), "UTF-8 com marca");
            byte[] latin = new byte[] { (byte)'p', 0xE3, (byte)'o' };   // "pão" em 1252
            T.Eq("pão", PreviewRules.Decode(latin, latin.Length, false), "1252 quando não é UTF-8 válido");
            byte[] u16 = new byte[] { 0xFF, 0xFE, (byte)'h', 0, (byte)'i', 0 };
            T.Eq("hi", PreviewRules.Decode(u16, u16.Length, false), "UTF-16");
            // cortado no meio de um "ç" (2 bytes): o pedaço não vira lixo nem troca a codificação
            byte[] cut = Encoding.UTF8.GetBytes("abç");
            string s = PreviewRules.Decode(cut, cut.Length - 1, true);
            T.True(s.StartsWith("ab", StringComparison.Ordinal) && s.EndsWith(PreviewRules.TextCut, StringComparison.Ordinal), "corte avisado: " + s);
            T.Eq("ab" + PreviewRules.TextCut, s, "caractere cortado fica de fora");
        }

        public static void Preview_Info_SizeAndDate()
        {
            var it = new Item { Name = "a.txt", Size = 2048, ModifiedUtc = new DateTime(2026, 1, 2, 3, 4, 0, DateTimeKind.Utc) };
            string info = PreviewRules.Info(it);
            T.True(info.StartsWith("2,0 KB", StringComparison.Ordinal), "tamanho: " + info);
            T.True(info.Contains("2026"), "data: " + info);
            T.Eq("", PreviewRules.Info(null), "nada");
        }
    }
}
