using B.Explorer.Core;
using System;
using System.Collections.Generic;

namespace B.Explorer.Tests
{
    public static partial class Cases
    {
        public static void Watch_Names_CollectsUntilTaken()
        {
            var w = new WatchNames(3);
            w.Add("a.txt");
            w.Add("A.TXT");
            w.Add("b");
            List<string> got = w.Take();
            T.Eq(2, got.Count, "o mesmo nome em outra caixa conta uma vez");
            T.Eq(0, w.Take().Count, "depois de tirar, começa vazio");
        }

        public static void Watch_Names_TooManyOrBadMeansWhole()
        {
            var w = new WatchNames(2);
            w.Add("a"); w.Add("b"); w.Add("c");
            T.Eq(true, w.Take() == null, "acima do limite: reler tudo");
            T.Eq(0, w.Take().Count, "o pedido de reler tudo é tirado junto");
            w.Add(@"sub\x");
            T.Eq(true, w.Take() == null, "nome com barra: reler tudo");
            w.Add("a");
            w.Overflow();
            T.Eq(true, w.Take() == null, "aviso perdido: reler tudo");
            w.Add("");
            T.Eq(true, w.Take() == null, "nome vazio: reler tudo");
        }

        public static void Model_Patch_RemovesAddsAndUpdatesInOrder()
        {
            Item keep = MdFile("b.txt");
            ListModel m = MdModel(MdFile("a.txt"), keep, MdFile("d.txt"), MdItem("pasta", true, 0, 0, ItemFlags.None));
            var fresh = new List<Item> { MdFile("c.txt"), MdItem("D.txt", false, 99, 0, ItemFlags.None) };
            m.Patch(new[] { "A.TXT", "c.txt", "d.txt", "sumiu.txt" },
                ListModel.Prepare(fresh, m.Key, m.Ascending, m.KeepOrder));
            T.Eq("pasta,b.txt,c.txt,D.txt", MdNames(m), "a saiu, c entrou, d trocado, sumiu ignorado");
            T.Eq(true, ReferenceEquals(keep, m[1]), "o que não mudou é o mesmo objeto");
            T.Eq(99L, m[3].Size, "o item mudado é o novo");
        }

        public static void Model_Patch_KeepsFilterAndHidden()
        {
            ListModel m = MdModel(MdFile("foto1.jpg"), MdFile("doc.txt"));
            m.Filter = "foto";
            m.Apply();
            var fresh = new List<Item> { MdFile("foto2.jpg"), MdFile("outro.txt"), MdItem("foto3.jpg", false, 0, 0, ItemFlags.Hidden) };
            m.Patch(new[] { "foto2.jpg", "outro.txt", "foto3.jpg" }, ListModel.Prepare(fresh, m.Key, m.Ascending, m.KeepOrder));
            T.Eq("foto1.jpg,foto2.jpg", MdNames(m), "filtro e ocultos continuam valendo");
            T.Eq(5, m.Total, "todos guardados");
        }
    }
}
