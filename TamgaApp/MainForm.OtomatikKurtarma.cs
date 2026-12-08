#region 1 - Kullanımlar
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Newtonsoft.Json;
#endregion

namespace TamgaApp
{
    public partial class MainForm
    {
        #region 2 - 🛟 31. OTOMATİK KURTARMA: Alanlar ve yollar
        private Timer kurtarmaZamanlayici;
        private string sonKurtarmaImzasi;      // Aynı durumu tekrar tekrar diske yazmamak için
        private bool kurtarmaDosyasiVar;
        private bool kurtarmaHatasiLoglandi;

        private static string KurtarmaDosyasi => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TamgaApp", "Kurtarma", "AktifSevkiyat.json");

        private static string AskiKlasoru => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "TamgaApp Yarım Sevkiyatlar");
        #endregion

        #region 3 - Kurulum (açılışta bir kez)
        private void OtomatikKurtarmayiKur()
        {
            // Önce bir önceki oturumdan kalan dosyayı askıya taşı, SONRA zamanlayıcıyı başlat.
            // (Ters sırada boş ekran görülüp kurtarma dosyası silinirdi.)
            KurtarmaDosyasiniAskiyaTasi();

            kurtarmaZamanlayici = new Timer { Interval = 2000 };
            kurtarmaZamanlayici.Tick += (s, e) => KurtarmaNoktasiAl();
            kurtarmaZamanlayici.Start();

            this.FormClosing += (s, e) => KurtarmaNoktasiAl();   // Normal kapanışta son durumu da yaz
            this.FormClosed += (s, e) => kurtarmaZamanlayici.Stop();
        }
        #endregion

        #region 4 - Ekran durumunu okuma (Beklet ile aynı biçim)
        /// <summary>Ekranda kaydedilmeye değer bir sevkiyat yoksa null döner.</summary>
        private YarimSevkiyatHafizasi EkranDurumunuOku()
        {
            if (clbBelgeNo.CheckedItems.Count == 0 || dgvMalzemeler.Rows.Count == 0) return null;

            var h = new YarimSevkiyatHafizasi
            {
                MusteriAdi = txtMusteriAdi.Text,
                BelgeNo = string.Join(", ", clbBelgeNo.CheckedItems.Cast<string>()),
                SevkMusteri = txtSevkMusteri.Text,
                BolunmusSevkiyatId = aktifBolunmusSevkiyatId,
                PaletSayisi = cmbSevkPaletSayisi.SelectedIndex != -1 ? Convert.ToInt32(cmbSevkPaletSayisi.SelectedItem) : 0
            };

            int toplamOkutulan = 0;
            foreach (DataGridViewRow row in dgvMalzemeler.Rows)
            {
                if (row.IsNewRow || row.Cells["Malzeme Kodu"].Value == null) continue;
                string anahtar = $"{row.Cells["Belge No"].Value}_{row.Cells["Malzeme Kodu"].Value}_{row.Cells["Açıklama"].Value}";
                int.TryParse(row.Cells["Okutulan"].Value?.ToString(), out int okutulan);
                toplamOkutulan += okutulan;
                h.AnaOkutulanlar[anahtar] = (h.AnaOkutulanlar.TryGetValue(anahtar, out int eski) ? eski : 0) + okutulan;
            }

            bool matristeVeriVar = false;
            for (int i = 0; i < dgvPaletMatrisi.Rows.Count; i++)
            {
                h.PaletMatrisiDurumu[i] = new Dictionary<int, string>();
                for (int j = 0; j < dgvPaletMatrisi.Columns.Count; j++)
                {
                    object v = dgvPaletMatrisi.Rows[i].Cells[j].Value;
                    if (v == null) continue;
                    h.PaletMatrisiDurumu[i][j] = v.ToString();
                    if (!string.IsNullOrWhiteSpace(v.ToString())) matristeVeriVar = true;
                }
            }

            // Hiçbir şey okutulmamışsa (sadece belge listelenmişse) kurtarılacak emek yok
            if (toplamOkutulan == 0 && !matristeVeriVar) return null;

            h.PaletBarkodlari = new Dictionary<string, string>(aktifPaletBarkodlari);
            return h;
        }
        #endregion

        #region 5 - Kurtarma noktası alma (zamanlayıcı)
        private void KurtarmaNoktasiAl()
        {
            try
            {
                var h = EkranDurumunuOku();

                // Ekran boşaldı (Askı/Beklet/Sevk/Temizle yapıldı) → kurtarma dosyasına gerek kalmadı
                if (h == null)
                {
                    if (kurtarmaDosyasiVar) { File.Delete(KurtarmaDosyasi); kurtarmaDosyasiVar = false; }
                    sonKurtarmaImzasi = null;
                    return;
                }

                string imza = JsonConvert.SerializeObject(h);   // KayitTarihi henüz boş: sadece içerik karşılaştırılır
                if (imza == sonKurtarmaImzasi) return;

                h.KayitTarihi = DateTime.Now;
                GuvenliYaz(KurtarmaDosyasi, JsonConvert.SerializeObject(h, Formatting.Indented));
                sonKurtarmaImzasi = imza;
                kurtarmaDosyasiVar = true;
            }
            catch (Exception ex)
            {
                if (!kurtarmaHatasiLoglandi) { Gunluk.Yaz("Sevkiyat", "Otomatik kurtarma noktası yazılamadı", ex.Message); kurtarmaHatasiLoglandi = true; }
            }
        }

        /// <summary>Elektrik kesintisine dayanıklı yazım: önce geçici dosyaya yazıp diske zorlar, sonra tek hamlede yer değiştirir.</summary>
        private static void GuvenliYaz(string yol, string icerik)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(yol));
            string gecici = yol + ".tmp";

            using (var fs = new FileStream(gecici, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            using (var sw = new StreamWriter(fs, new UTF8Encoding(false)))
            {
                sw.Write(icerik);
                sw.Flush();
                fs.Flush(true);   // Windows önbelleğini atlayıp fiziksel diske yaz
            }

            if (File.Exists(yol)) File.Replace(gecici, yol, null, true);
            else File.Move(gecici, yol);
        }
        #endregion

        #region 6 - Açılışta kurtarma dosyasını askı listesine taşıma
        private void KurtarmaDosyasiniAskiyaTasi()
        {
            try
            {
                string gecici = KurtarmaDosyasi + ".tmp";
                if (File.Exists(gecici)) File.Delete(gecici);   // Yarım kalmış yazım; asıl dosya sağlamdır
                if (!File.Exists(KurtarmaDosyasi)) return;

                var h = JsonConvert.DeserializeObject<YarimSevkiyatHafizasi>(File.ReadAllText(KurtarmaDosyasi));
                if (h == null || h.AnaOkutulanlar == null || h.AnaOkutulanlar.Count == 0) { File.Delete(KurtarmaDosyasi); return; }

                Directory.CreateDirectory(AskiKlasoru);
                string musteri = string.Join("_", (h.MusteriAdi ?? "").Split(Path.GetInvalidFileNameChars()));
                if (string.IsNullOrWhiteSpace(musteri)) musteri = "BelirtilmeyenFirma";

                string temelAd = $"[KURTARMA] {musteri} - {h.KayitTarihi:dd.MM.yyyy HH-mm-ss}";
                string hedef = Path.Combine(AskiKlasoru, temelAd + ".json");
                for (int sayac = 1; File.Exists(hedef); sayac++)
                    hedef = Path.Combine(AskiKlasoru, $"{temelAd} ({sayac}).json");

                File.Move(KurtarmaDosyasi, hedef);
                Gunluk.Yaz("Sevkiyat", "Yarım kalan sevkiyat kurtarıldı", Path.GetFileName(hedef));

                btnYarimGetir_Click(null, null);   // Askı listesini yenile
                this.Shown += (s, e) => MessageBox.Show(
                    "Program son kapanışta açık bir sevkiyatla kapanmış (elektrik kesintisi / çökme).\n\n" +
                    "Yaptığınız işlemler kurtarıldı ve askı listesine eklendi:\n👉 " + Path.GetFileNameWithoutExtension(hedef) +
                    "\n\nListeden seçip 'Kaldığım Yerden Devam Et' ile devam edebilirsiniz.",
                    "Yarım Kalan Sevkiyat Kurtarıldı", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Gunluk.Yaz("Sevkiyat", "Kurtarma dosyası askıya taşınamadı", ex.Message);
            }
        }
        #endregion
    }
}