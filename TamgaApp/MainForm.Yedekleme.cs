#region 1 - Kullanımlar
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
#endregion

namespace TamgaApp
{
    #region 2 - Veri modelleri

    /// <summary>Yedekleme ayarları. %LocalAppData%\TamgaApp\YedekAyarlari.json içinde tutulur (yedeğin içine girmez, geri yüklemede ezilmez).</summary>
    public class YedekAyarlari
    {
        public string AnaKlasor { get; set; } = "";
        public string IkinciKlasor { get; set; } = "";
        public int AralikSaat { get; set; } = 4;
        public bool KapanistaYedekAl { get; set; } = true;
        public int SonYedekAdedi { get; set; } = 10;     // Her durumda tutulan en yeni yedek sayısı
        public int GunlukSaklaGun { get; set; } = 30;    // Son N gün için günde 1 yedek
        public int AylikSaklaAy { get; set; } = 12;      // Son N ay için ayda 1 yedek
        public DateTime? SonBasariliYedek { get; set; }
        public string SonHata { get; set; }
    }

    /// <summary>Her ZIP'in içindeki manifest.json: dosya listesi + SHA-256 özetleri. Doğrulama bununla yapılır.</summary>
    public class YedekManifesti
    {
        public int Bicim { get; set; } = 2;
        public string Uygulama { get; set; } = "TamgaApp";
        public string Surum { get; set; }
        public DateTime Tarih { get; set; }
        public string Tur { get; set; }
        public string Bilgisayar { get; set; }
        public string Kullanici { get; set; }
        public List<YedekDosyaKaydi> Dosyalar { get; set; } = new List<YedekDosyaKaydi>();
        public List<string> Atlananlar { get; set; } = new List<string>();
        public Dictionary<string, string> Ayarlar { get; set; } = new Dictionary<string, string>();
    }

    public class YedekDosyaKaydi
    {
        public string Yol { get; set; }
        public long Boyut { get; set; }
        public string Sha256 { get; set; }
    }

    public class YedekBilgisi
    {
        public string Yol { get; set; }
        public DateTime Tarih { get; set; }
        public string Tur { get; set; }
        public long Boyut { get; set; }
        public string Konum { get; set; }
    }

    #endregion

    public partial class MainForm
    {
        #region 3 - 🛡️ 28. YEDEKLEME: Sabitler, alanlar, yollar

        private const string YedekOnEki = "TamgaApp_Yedek_";
        private static readonly Regex YedekAdiDeseni = new Regex(@"^TamgaApp_Yedek_(\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2})_([A-Za-z]+)\.zip$", RegexOptions.IgnoreCase);

        /// <summary>Masaüstündeki iş klasörleri (yeni ve eski adlarıyla). Yalnızca var olanlar yedeklenir.</summary>
        private static readonly string[] YedeklenenMasaustuKlasorleri =
        {
            "TamgaApp Tamamlanan Sevkiyatlar",
            "TamgaApp Yarım Sevkiyatlar",
            "TamgaApp Depo Sayımları",
            "TamgaApp Sayım Raporları",
            "TamgaApp Sevkiyat Raporları",
            "Günlük Üretim Takip"
        };

        /// <summary>AppData\TamgaApp altında yedeğe girmeyen klasörler (tarayıcı önbelleği, geçici yazdırma, anlık kurtarma dosyası).</summary>
        private static readonly string[] AtlananAppDataKlasorleri = { "EBWebView", "EtiketPrintAktif", "Kurtarma" };

        private readonly System.Threading.SemaphoreSlim yedeklemeKilidi = new System.Threading.SemaphoreSlim(1, 1);
        private Timer yedekZamanlayici;
        private YedekAyarlari yedekAyar = new YedekAyarlari();
        private bool otomatikYedekHatasiBildirildi;
        private Label lblYedekDurum;

        private string anaVeriKlasoru => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TamgaApp");
        private string yedeklerKlasoru => yedekAyar?.AnaKlasor ?? "";

        private static string YedekAyarDosyasi => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TamgaApp", "YedekAyarlari.json");
        private static string GeriYuklemeOncesiKlasoru => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TamgaApp", "GeriYuklemeOncesi");
        private static string DbDosyaAdi => Path.GetFileName(DbHelper.DbPath);
        private static string DbGirdiAdi => "AppData/Veritabani/" + DbDosyaAdi;

        private class YedekSonucu
        {
            public string Yol;
            public DateTime Tarih;
            public string Uyari;
        }

        #endregion

        #region 4 - Ayarları okuma / yazma

        private void YedekAyarlariniYukle()
        {
            try
            {
                if (File.Exists(YedekAyarDosyasi))
                    yedekAyar = JsonConvert.DeserializeObject<YedekAyarlari>(File.ReadAllText(YedekAyarDosyasi)) ?? new YedekAyarlari();
            }
            catch (Exception ex)
            {
                yedekAyar = new YedekAyarlari();
                Gunluk.Yaz("Yedekleme", "Yedek ayarları okunamadı, varsayılanlar kullanılıyor", ex.Message);
            }

            yedekAyar.AralikSaat = Math.Max(1, Math.Min(24, yedekAyar.AralikSaat));
            yedekAyar.SonYedekAdedi = Math.Max(3, Math.Min(200, yedekAyar.SonYedekAdedi));
            yedekAyar.GunlukSaklaGun = Math.Max(0, Math.Min(365, yedekAyar.GunlukSaklaGun));
            yedekAyar.AylikSaklaAy = Math.Max(0, Math.Min(120, yedekAyar.AylikSaklaAy));
        }

        private void YedekAyarlariniKaydet()
        {
            try { GuvenliYaz(YedekAyarDosyasi, JsonConvert.SerializeObject(yedekAyar, Formatting.Indented)); }
            catch (Exception ex) { Gunluk.Yaz("Yedekleme", "Yedek ayarları kaydedilemedi", ex.Message); }
        }

        #endregion

        #region 5 - Başlatma, zamanlayıcı, kapanış yedeği

        /// <summary>MainForm_Load içinden çağrılır.</summary>
        public void YedeklemeMotorunuBaslat()
        {
            YedekAyarlariniYukle();
            sonYedekZamani = SonBasariliYedekZamani();
            YonetimSekmesineYedeklemeUIEkle();

            // Yarım kalmış .tmp yedekleri, eski geri dönüş klasörlerini ve geçici DB kopyalarını arka planda temizle
            Task.Run(() => { YarimKalanYedekleriTemizle(); EskiGeriDonusKlasorleriniTemizle(); });

            // İlk denetim açılıştan 1 dk sonra, sonra 10 dakikada bir. "Son yedek X saatten eskiyse al" kuralı
            // hem açılış yedeğini hem de çalışırken 4 saatte bir yedeği tek noktadan karşılar.
            yedekZamanlayici = new Timer { Interval = 60 * 1000 };
            yedekZamanlayici.Tick += async (s, e) =>
            {
                yedekZamanlayici.Interval = 10 * 60 * 1000;
                await OtomatikYedekGerekiyorsaAlAsync();
            };
            yedekZamanlayici.Start();

            this.Shown += (s, e) =>
            {
                if (!string.IsNullOrWhiteSpace(yedekAyar.AnaKlasor)) return;
                if (AktifOturumTamYetkiliMi())
                {
                    var c = MessageBox.Show(
                        "Yedek klasörü henüz seçilmedi, bu yüzden OTOMATİK YEDEK ALINMIYOR.\n\n" +
                        "Elektrik kesintisi, disk arızası veya yanlışlıkla silme durumunda verilerinizi geri getirebilmek için " +
                        "şimdi bir yedek klasörü seçmek ister misiniz?\n\n(Öneri: D: sürücüsü, harici disk veya ağ klasörü)",
                        "Yedekleme Kapalı", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (c == DialogResult.Yes) YedekAyarlariPenceresiniAc();
                }
                else
                {
                    Bildirim.Goster("Otomatik yedek kapalı", "Yönetici henüz bir yedek klasörü seçmedi.", BildirimTuru.Uyari, 8000);
                }
            };
        }

        private async Task OtomatikYedekGerekiyorsaAlAsync()
        {
            if (string.IsNullOrWhiteSpace(yedekAyar.AnaKlasor)) return;
            if (sonYedekZamani.HasValue && (DateTime.Now - sonYedekZamani.Value).TotalHours < yedekAyar.AralikSaat) return;

            try
            {
                await YedekAlCekirdekAsync("Otomatik", false);
                otomatikYedekHatasiBildirildi = false;
            }
            catch (Exception ex)
            {
                YedeklemeHatasiniKaydet(ex);
                if (!otomatikYedekHatasiBildirildi)
                {
                    otomatikYedekHatasiBildirildi = true; // Aynı hata için 10 dakikada bir bildirim yağmasın
                    Bildirim.Goster("Otomatik yedek alınamadı", ex.Message, BildirimTuru.Uyari, 10000, () => YedekAyarlariPenceresiniAc());
                }
            }
        }

        /// <summary>CikisAnimasyonuVeKapat içinden çağrılır. Son yedek 30 dk'dan eskiyse kapanırken bir yedek daha alır (en fazla 2 dk bekler).</summary>
        private async Task KapanisYedeginiAlAsync()
        {
            try
            {
                if (!yedekAyar.KapanistaYedekAl || string.IsNullOrWhiteSpace(yedekAyar.AnaKlasor)) return;
                if (sonYedekZamani.HasValue && (DateTime.Now - sonYedekZamani.Value).TotalMinutes < 30) return;

                Task<string> yedek = YedekAlCekirdekAsync("Kapanis", false);
                await Task.WhenAny(yedek, Task.Delay(TimeSpan.FromMinutes(2)));
            }
            catch (Exception ex)
            {
                YedeklemeHatasiniKaydet(ex);
            }
        }

        #endregion

        #region 6 - Yedek alma çekirdeği

        /// <summary>Eski kodla uyumluluk (komut paleti, Ana Panel kartı): elle yedek.</summary>
        private Task<string> YedekAlAsync()
        {
            return YedekAlCekirdekAsync("Elle", true);
        }

        /// <param name="tur">Otomatik, Elle, Kapanis, GeriYuklemeOncesi</param>
        /// <param name="kilitBekle">false ise başka bir yedek sürüyorsa beklemeden null döner.</param>
        private async Task<string> YedekAlCekirdekAsync(string tur, bool kilitBekle)
        {
            string anaKlasor = yedekAyar.AnaKlasor;
            string ikinciKlasor = yedekAyar.IkinciKlasor;

            if (string.IsNullOrWhiteSpace(anaKlasor))
            {
                if (tur != "GeriYuklemeOncesi")
                    throw new InvalidOperationException("Yedek klasörü seçilmedi. Ayarlar > Yönetim > Yedek Ayarları'ndan bir klasör seçin.");
                anaKlasor = GeriYuklemeOncesiKlasoru;
            }

            // Ayarlar ve sürüm bilgisi UI iş parçacığında okunur, arka plana hazır verilir
            Dictionary<string, string> ayarlar = AyarlariDisaAktar();
            string surum = Guncelleme.KuruluSurum;
            string kullanici = AktifKullaniciAdi;

            if (kilitBekle) await yedeklemeKilidi.WaitAsync();
            else if (!await yedeklemeKilidi.WaitAsync(0)) return null;

            try
            {
                AdminTraceYaz("BİLGİ", "Yedekleme", tur + " yedek başladı.");
                YedekSonucu sonuc = await Task.Run(() => YedekDosyasiOlustur(anaKlasor, ikinciKlasor, tur, surum, kullanici, ayarlar));

                sonYedekZamani = sonuc.Tarih;
                yedekAyar.SonBasariliYedek = sonuc.Tarih;
                yedekAyar.SonHata = null;
                YedekAyarlariniKaydet();

                Gunluk.Yaz("Yedekleme", YedekTuruAdi(tur) + " yedek alındı", sonuc.Yol + (sonuc.Uyari != null ? " | " + sonuc.Uyari : ""));
                AdminTraceYaz("BİLGİ", "Yedekleme", "Yedek doğrulandı ve tamamlandı.");
                YedekDurumunuGuncelle();

                if (sonuc.Uyari != null)
                    Bildirim.Goster("Yedek alındı, uyarı var", sonuc.Uyari, BildirimTuru.Uyari, 10000);

                return sonuc.Yol;
            }
            finally
            {
                yedeklemeKilidi.Release();
            }
        }

        /// <summary>
        /// Arka planda çalışır. Adımlar: (1) SQLite'ın kendi yedekleme API'siyle tutarlı anlık kopya,
        /// (2) tek ZIP'e yazma + her dosyanın SHA-256 özeti, (3) ZIP'i baştan sona okuyup doğrulama,
        /// (4) .tmp → .zip (yarım yedek asla geçerli görünmez), (5) ikinci kopya, (6) saklama politikası.
        /// </summary>
        private YedekSonucu YedekDosyasiOlustur(string anaKlasor, string ikinciKlasor, string tur, string surum, string kullanici, Dictionary<string, string> ayarlar)
        {
            Directory.CreateDirectory(anaKlasor);

            DateTime tarih = DateTime.Now;
            string hedef = Path.Combine(anaKlasor, YedekAdi(tarih, tur));
            while (File.Exists(hedef)) { tarih = tarih.AddSeconds(1); hedef = Path.Combine(anaKlasor, YedekAdi(tarih, tur)); }

            string gecici = hedef + ".tmp";
            string dbAnlik = Path.Combine(Path.GetTempPath(), "TamgaApp_db_" + Guid.NewGuid().ToString("N") + ".db");

            var manifest = new YedekManifesti
            {
                Surum = surum,
                Tarih = tarih,
                Tur = tur,
                Bilgisayar = Environment.MachineName,
                Kullanici = kullanici,
                Ayarlar = ayarlar ?? new Dictionary<string, string>()
            };

            try
            {
                // 1) Veritabanının tutarlı anlık görüntüsü (program açıkken File.Copy yarım yazılmış sayfa kopyalayabilir)
                if (!File.Exists(DbHelper.DbPath)) throw new FileNotFoundException("Veritabanı bulunamadı: " + DbHelper.DbPath);
                VeritabaniAnlikGoruntusuAl(DbHelper.DbPath, dbAnlik);
                VeritabaniniDogrula(dbAnlik);

                // 2) ZIP
                using (var fs = new FileStream(gecici, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
                {
                    using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, true, Encoding.UTF8))
                    {
                        ZipeDosyaEkle(zip, dbAnlik, DbGirdiAdi, manifest);

                        if (Directory.Exists(anaVeriKlasoru))
                            KlasoruZipeEkle(zip, anaVeriKlasoru, "AppData", manifest, AppDataGirdisiAtlansinMi);

                        string masaustu = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                        foreach (string k in YedeklenenMasaustuKlasorleri)
                        {
                            string yol = Path.Combine(masaustu, k);
                            if (Directory.Exists(yol)) KlasoruZipeEkle(zip, yol, "Masaustu/" + k, manifest, null);
                        }

                        ZipArchiveEntry mGirdi = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
                        using (var w = new StreamWriter(mGirdi.Open(), new UTF8Encoding(false)))
                            w.Write(JsonConvert.SerializeObject(manifest, Formatting.Indented));
                    }
                    fs.Flush(true);
                }

                // 3) Doğrulama
                YedekDosyasiniDogrula(gecici, true);

                // 4) Tamamlandı olarak işaretle
                File.Move(gecici, hedef);

                string uyari = manifest.Atlananlar.Count > 0
                    ? manifest.Atlananlar.Count + " dosya başka bir program tarafından kilitli olduğu için atlandı: " + string.Join(", ", manifest.Atlananlar.Take(3))
                    : null;

                // 5) İkinci kopya (başarısız olursa ana yedek yine geçerlidir)
                bool ikinciVar = !string.IsNullOrWhiteSpace(ikinciKlasor) && !AyniKlasorMu(ikinciKlasor, anaKlasor);
                if (ikinciVar)
                {
                    try { IkinciKopyayiOlustur(hedef, ikinciKlasor); }
                    catch (Exception ex) { uyari = (uyari == null ? "" : uyari + " | ") + "İkinci kopya alınamadı (" + ikinciKlasor + "): " + ex.Message; }
                }

                // 6) Saklama politikası
                SaklamaPolitikasiniUygula(anaKlasor);
                if (ikinciVar) SaklamaPolitikasiniUygula(ikinciKlasor);

                return new YedekSonucu { Yol = hedef, Tarih = tarih, Uyari = uyari };
            }
            catch
            {
                DosyaSessizSil(gecici);
                throw;
            }
            finally
            {
                DosyaSessizSil(dbAnlik);
            }
        }

        private static string YedekAdi(DateTime tarih, string tur)
        {
            return YedekOnEki + tarih.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + "_" + tur + ".zip";
        }

        private static void VeritabaniAnlikGoruntusuAl(string kaynak, string hedef)
        {
            var kb = new SqliteConnectionStringBuilder { DataSource = kaynak, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
            var hb = new SqliteConnectionStringBuilder { DataSource = hedef, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false };
            using (var k = new SqliteConnection(kb.ToString()))
            using (var h = new SqliteConnection(hb.ToString()))
            {
                k.Open();
                h.Open();
                k.BackupDatabase(h);
            }
        }

        /// <summary>Dosyanın açılabilir, bütünlük denetiminden geçen ve gerçekten TamgaApp veritabanı olduğunu doğrular.</summary>
        private static void VeritabaniniDogrula(string dbYolu)
        {
            if (!File.Exists(dbYolu)) throw new InvalidDataException("Veritabanı dosyası bulunamadı: " + dbYolu);

            var b = new SqliteConnectionStringBuilder { DataSource = dbYolu, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
            using (var c = new SqliteConnection(b.ToString()))
            {
                c.Open();
                using (var cmd = c.CreateCommand())
                {
                    cmd.CommandText = "PRAGMA integrity_check;";
                    string sonuc = Convert.ToString(cmd.ExecuteScalar());
                    if (!string.Equals(sonuc, "ok", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Veritabanı bütünlük denetimini geçemedi: " + sonuc);

                    cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='Kullanicilar';";
                    if (Convert.ToInt32(cmd.ExecuteScalar()) == 0)
                        throw new InvalidDataException("Dosya bir TamgaApp veritabanı değil (Kullanicilar tablosu yok).");
                }
            }
        }

        private static void ZipeDosyaEkle(ZipArchive zip, string kaynak, string girdiAdi, YedekManifesti m)
        {
            FileStream src;
            try { src = new FileStream(kaynak, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
            catch (IOException) { m.Atlananlar.Add(girdiAdi); return; }
            catch (UnauthorizedAccessException) { m.Atlananlar.Add(girdiAdi); return; }

            using (src)
            using (var sha = SHA256.Create())
            {
                ZipArchiveEntry girdi = zip.CreateEntry(girdiAdi, CompressionLevel.Optimal);
                try { girdi.LastWriteTime = File.GetLastWriteTime(kaynak); } catch (ArgumentOutOfRangeException) { }

                long boyut = 0;
                byte[] tampon = new byte[81920];
                using (Stream hedef = girdi.Open())
                {
                    int n;
                    while ((n = src.Read(tampon, 0, tampon.Length)) > 0)
                    {
                        sha.TransformBlock(tampon, 0, n, null, 0);
                        hedef.Write(tampon, 0, n);
                        boyut += n;
                    }
                }
                sha.TransformFinalBlock(new byte[0], 0, 0);
                m.Dosyalar.Add(new YedekDosyaKaydi { Yol = girdiAdi, Boyut = boyut, Sha256 = OzetHex(sha.Hash) });
            }
        }

        /// <summary>Klasörü alt klasörleriyle ZIP'e ekler. Junction/kısayol klasörleri ve .tmp dosyaları atlanır.</summary>
        private static void KlasoruZipeEkle(ZipArchive zip, string kok, string onEk, YedekManifesti m, Func<string, bool> atla)
        {
            var bekleyen = new Stack<string>();
            bekleyen.Push(kok);

            while (bekleyen.Count > 0)
            {
                string klasor = bekleyen.Pop();

                foreach (string alt in Directory.GetDirectories(klasor))
                {
                    if ((File.GetAttributes(alt) & FileAttributes.ReparsePoint) != 0) continue;
                    if (atla != null && atla(GoreliYol(kok, alt) + "/")) continue;
                    bekleyen.Push(alt);
                }

                foreach (string dosya in Directory.GetFiles(klasor))
                {
                    if (dosya.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                    string goreli = GoreliYol(kok, dosya);
                    if (atla != null && atla(goreli)) continue;
                    ZipeDosyaEkle(zip, dosya, onEk + "/" + goreli, m);
                }
            }
        }

        private static string GoreliYol(string kok, string yol)
        {
            string k = kok.TrimEnd('\\', '/');
            return yol.Substring(k.Length).TrimStart('\\', '/').Replace('\\', '/');
        }

        private static bool AppDataGirdisiAtlansinMi(string goreli)
        {
            string[] parcalar = goreli.Split('/');
            if (parcalar.Length > 1 && AtlananAppDataKlasorleri.Any(a => string.Equals(a, parcalar[0], StringComparison.OrdinalIgnoreCase))) return true;
            if (parcalar.Any(p => string.Equals(p, "EBWebView", StringComparison.OrdinalIgnoreCase))) return true;
            // Canlı DB ve yan dosyaları (journal/wal/shm) atlanır; DB yerine tutarlı anlık kopyası eklenir
            if (goreli.StartsWith("Veritabani/" + DbDosyaAdi, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static void IkinciKopyayiOlustur(string kaynakZip, string klasor)
        {
            Directory.CreateDirectory(klasor);
            string hedef = Path.Combine(klasor, Path.GetFileName(kaynakZip));
            string gecici = hedef + ".tmp";

            File.Copy(kaynakZip, gecici, true);
            if (!string.Equals(DosyaOzeti(kaynakZip), DosyaOzeti(gecici), StringComparison.Ordinal))
            {
                DosyaSessizSil(gecici);
                throw new IOException("Kopya doğrulanamadı (özet eşleşmedi).");
            }
            if (File.Exists(hedef)) File.Delete(hedef);
            File.Move(gecici, hedef);
        }

        #endregion

        #region 7 - Doğrulama, listeleme, saklama politikası

        /// <summary>ZIP'teki her dosyanın boyut ve SHA-256 özetini manifest ile karşılaştırır; istenirse veritabanını açıp denetler.</summary>
        private static YedekManifesti YedekDosyasiniDogrula(string zipYolu, bool veritabaniniDenetle)
        {
            using (var fs = new FileStream(zipYolu, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read, false, Encoding.UTF8))
            {
                YedekManifesti m = ManifestiOku(zip);
                if (m == null) throw new InvalidDataException("Dosyada manifest.json yok; bu bir TamgaApp yedeği değil ya da eski biçimde.");

                foreach (YedekDosyaKaydi k in m.Dosyalar)
                {
                    ZipArchiveEntry e = zip.GetEntry(k.Yol);
                    if (e == null) throw new InvalidDataException("Yedekte eksik dosya: " + k.Yol);
                    if (e.Length != k.Boyut) throw new InvalidDataException("Boyutu tutmayan dosya: " + k.Yol);

                    using (Stream s = e.Open())
                    using (var sha = SHA256.Create())
                    {
                        if (!string.Equals(OzetHex(sha.ComputeHash(s)), k.Sha256, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("Bozuk dosya (özet tutmuyor): " + k.Yol);
                    }
                }

                if (veritabaniniDenetle)
                {
                    ZipArchiveEntry db = zip.GetEntry(DbGirdiAdi);
                    if (db == null) throw new InvalidDataException("Yedekte veritabanı yok.");
                    string gecici = Path.Combine(Path.GetTempPath(), "TamgaApp_db_" + Guid.NewGuid().ToString("N") + ".db");
                    try
                    {
                        GirdiyiDosyayaCikar(db, gecici);
                        VeritabaniniDogrula(gecici);
                    }
                    finally { DosyaSessizSil(gecici); }
                }

                return m;
            }
        }

        private static YedekManifesti ManifestiOku(ZipArchive zip)
        {
            ZipArchiveEntry e = zip.GetEntry("manifest.json");
            if (e == null) return null;
            using (var r = new StreamReader(e.Open(), Encoding.UTF8))
                return JsonConvert.DeserializeObject<YedekManifesti>(r.ReadToEnd());
        }

        private static List<YedekBilgisi> YedekleriListele(string klasor, string konumAdi = "")
        {
            var liste = new List<YedekBilgisi>();
            if (string.IsNullOrWhiteSpace(klasor) || !Directory.Exists(klasor)) return liste;

            foreach (FileInfo f in new DirectoryInfo(klasor).GetFiles(YedekOnEki + "*.zip"))
            {
                Match m = YedekAdiDeseni.Match(f.Name);
                if (!m.Success) continue;
                DateTime t;
                if (!DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) continue;
                liste.Add(new YedekBilgisi { Yol = f.FullName, Tarih = t, Tur = m.Groups[2].Value, Boyut = f.Length, Konum = konumAdi });
            }
            return liste.OrderByDescending(y => y.Tarih).ToList();
        }

        private DateTime? SonBasariliYedekZamani()
        {
            DateTime? sonuc = yedekAyar.SonBasariliYedek;
            try
            {
                YedekBilgisi son = YedekleriListele(yedekAyar.AnaKlasor).FirstOrDefault();
                if (son != null && (!sonuc.HasValue || son.Tarih > sonuc.Value)) sonuc = son.Tarih;
            }
            catch { /* Klasör erişilemezse ayarlardaki son tarih kullanılır */ }
            return sonuc;
        }

        /// <summary>
        /// Dede-baba-oğul saklama: en yeni N yedek + son X gün için günde 1 + son Y ay için ayda 1
        /// + son 30 günün "geri yükleme öncesi" yedekleri tutulur; gerisi silinir.
        /// </summary>
        private void SaklamaPolitikasiniUygula(string klasor)
        {
            try
            {
                List<YedekBilgisi> yedekler = YedekleriListele(klasor);
                if (yedekler.Count == 0) return;

                DateTime simdi = DateTime.Now;
                var tutulacak = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (YedekBilgisi y in yedekler.Take(yedekAyar.SonYedekAdedi)) tutulacak.Add(y.Yol);
                foreach (var g in yedekler.Where(y => y.Tarih >= simdi.AddDays(-yedekAyar.GunlukSaklaGun)).GroupBy(y => y.Tarih.Date)) tutulacak.Add(g.First().Yol);
                foreach (var g in yedekler.Where(y => y.Tarih >= simdi.AddMonths(-yedekAyar.AylikSaklaAy)).GroupBy(y => y.Tarih.Year * 100 + y.Tarih.Month)) tutulacak.Add(g.First().Yol);
                foreach (YedekBilgisi y in yedekler.Where(y => y.Tur == "GeriYuklemeOncesi" && y.Tarih >= simdi.AddDays(-30))) tutulacak.Add(y.Yol);

                foreach (YedekBilgisi y in yedekler)
                    if (!tutulacak.Contains(y.Yol)) DosyaSessizSil(y.Yol);
            }
            catch (Exception ex)
            {
                Gunluk.Yaz("Yedekleme", "Eski yedekler temizlenemedi", klasor + " | " + ex.Message);
            }
        }

        private void YarimKalanYedekleriTemizle()
        {
            foreach (string klasor in new[] { yedekAyar.AnaKlasor, yedekAyar.IkinciKlasor, GeriYuklemeOncesiKlasoru })
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(klasor) || !Directory.Exists(klasor)) continue;
                    foreach (FileInfo f in new DirectoryInfo(klasor).GetFiles(YedekOnEki + "*.zip.tmp"))
                        if (f.LastWriteTime < DateTime.Now.AddHours(-1)) DosyaSessizSil(f.FullName);
                }
                catch { }
            }
            try
            {
                foreach (FileInfo f in new DirectoryInfo(Path.GetTempPath()).GetFiles("TamgaApp_db_*.db"))
                    if (f.LastWriteTime < DateTime.Now.AddDays(-1)) DosyaSessizSil(f.FullName);
            }
            catch { }
        }

        #endregion

        #region 8 - Geri yükleme

        /// <summary>
        /// Program açılırken çağrılır (MainForm_Load). Geri yükleme sırasında program kapandıysa ve
        /// AppData\TamgaApp klasörü yoksa, korunan eski klasörü yerine geri koyar.
        /// </summary>
        private void GeriYuklemeKesintisiniKurtar()
        {
            if (Directory.Exists(anaVeriKlasoru)) return;

            string hedef = Path.GetFullPath(anaVeriKlasoru).TrimEnd('\\');
            string ust = Path.GetDirectoryName(hedef);
            if (string.IsNullOrEmpty(ust) || !Directory.Exists(ust)) return;

            string geriDonus = Directory.GetDirectories(ust, Path.GetFileName(hedef) + ".rollback-*")
                .OrderByDescending(Directory.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (geriDonus == null) return;

            try
            {
                Directory.Move(geriDonus, hedef);
                Gunluk.Yaz("Yedekleme", "Yarım kalan geri yükleme geri alındı", geriDonus);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Önceki veri klasörü geri alınamadı. Veriler bu klasörde korunuyor:\n" + geriDonus + "\n\n" + ex.Message,
                    "Kurtarma Gerekli", MessageBoxButtons.OK, MessageBoxIcon.Error);
                throw;
            }
        }

        /// <summary>Başarılı geri yüklemelerden kalan TamgaApp.rollback-* klasörlerinin en yeni 2 tanesini tutar, 7 günden eskileri siler.</summary>
        private void EskiGeriDonusKlasorleriniTemizle()
        {
            try
            {
                string hedef = Path.GetFullPath(anaVeriKlasoru).TrimEnd('\\');
                string ust = Path.GetDirectoryName(hedef);
                if (string.IsNullOrEmpty(ust) || !Directory.Exists(ust)) return;

                var eskiler = new DirectoryInfo(ust).GetDirectories(Path.GetFileName(hedef) + ".rollback-*")
                    .Concat(new DirectoryInfo(ust).GetDirectories(Path.GetFileName(hedef) + ".restore-staging-*"))
                    .OrderByDescending(d => d.LastWriteTime)
                    .ToList();

                foreach (DirectoryInfo d in eskiler.Skip(2).Where(d => d.LastWriteTime < DateTime.Now.AddDays(-7)))
                    DizinSessizSil(d.FullName);
            }
            catch { }
        }

        private async Task GeriYukleAsync(string zipYolu, bool appData, bool masaustu, Action<string> durum)
        {
            durum?.Invoke("Yedek doğrulanıyor…");
            YedekManifesti m = await Task.Run(() => YedekDosyasiniDogrula(zipYolu, true));

            durum?.Invoke("Mevcut verilerin güvenlik yedeği alınıyor…");
            await YedekAlCekirdekAsync("GeriYuklemeOncesi", true);

            // Geri yükleme sırasında AppData'ya yazan zamanlayıcılar durdurulur
            yedekZamanlayici?.Stop();
            kurtarmaZamanlayici?.Stop();

            await yedeklemeKilidi.WaitAsync();
            try
            {
                durum?.Invoke("Veriler geri yükleniyor…");
                SqliteConnection.ClearAllPools(); // Havuzdaki açık bağlantılar DB dosyasını kilitler, klasör taşınamaz
                await Task.Run(() => GeriYuklemeyiUygula(zipYolu, appData, masaustu));
                if (appData) AyarlariIceAktar(m.Ayarlar);
            }
            catch
            {
                yedekZamanlayici?.Start();
                kurtarmaZamanlayici?.Start();
                throw;
            }
            finally
            {
                yedeklemeKilidi.Release();
            }
        }

        private void GeriYuklemeyiUygula(string zipYolu, bool appData, bool masaustu)
        {
            string kimlik = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);

            using (var fs = new FileStream(zipYolu, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read, false, Encoding.UTF8))
            {
                if (appData)
                {
                    string hedef = Path.GetFullPath(anaVeriKlasoru).TrimEnd('\\');
                    string ust = Path.GetDirectoryName(hedef);
                    string staging = Path.Combine(ust, Path.GetFileName(hedef) + ".restore-staging-" + kimlik);
                    string rollback = Path.Combine(ust, Path.GetFileName(hedef) + ".rollback-" + kimlik);

                    try
                    {
                        if (OnEkliGirdileriCikar(zip, "AppData/", staging) == 0)
                            throw new InvalidDataException("Yedekte program verisi (AppData) yok.");
                        VeritabaniniDogrula(Path.Combine(staging, "Veritabani", DbDosyaAdi));

                        // Şu anki açık sevkiyatın anlık kurtarma dosyası yedekte yoktur; kaybolmasın diye taşınır
                        string kurtarma = Path.Combine(hedef, "Kurtarma");
                        if (Directory.Exists(kurtarma)) KlasorKopyalaBasit(kurtarma, Path.Combine(staging, "Kurtarma"));

                        bool tasindi = false;
                        if (Directory.Exists(hedef)) { Directory.Move(hedef, rollback); tasindi = true; }
                        try { Directory.Move(staging, hedef); }
                        catch
                        {
                            if (tasindi) Directory.Move(rollback, hedef);
                            throw;
                        }
                    }
                    catch
                    {
                        DizinSessizSil(staging);
                        throw;
                    }
                }

                if (masaustu)
                {
                    string masaustuYol = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                    List<string> klasorler = zip.Entries
                        .Where(e => e.FullName.StartsWith("Masaustu/", StringComparison.Ordinal))
                        .Select(e => e.FullName.Split('/'))
                        .Where(p => p.Length > 2)
                        .Select(p => p[1])
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Where(k => YedeklenenMasaustuKlasorleri.Contains(k, StringComparer.OrdinalIgnoreCase))
                        .ToList();

                    foreach (string k in klasorler)
                    {
                        string hedefK = Path.Combine(masaustuYol, k);
                        string staging = Path.Combine(masaustuYol, "." + k + ".geriyukleme-" + kimlik);
                        string eski = Path.Combine(masaustuYol, "." + k + ".eski-" + kimlik);

                        try
                        {
                            OnEkliGirdileriCikar(zip, "Masaustu/" + k + "/", staging);
                            bool tasindi = false;
                            if (Directory.Exists(hedefK)) { Directory.Move(hedefK, eski); tasindi = true; }
                            try { Directory.Move(staging, hedefK); }
                            catch
                            {
                                if (tasindi) Directory.Move(eski, hedefK);
                                throw;
                            }
                            if (tasindi) DizinSessizSil(eski); // Eski hâli "geri yükleme öncesi" yedeğinde duruyor
                        }
                        catch (Exception ex)
                        {
                            DizinSessizSil(staging);
                            throw new IOException("Masaüstü klasörü geri yüklenemedi: " + k + " (klasör veya içindeki bir dosya açık olabilir).", ex);
                        }
                    }
                }
            }
        }

        /// <summary>ZIP'te verilen önekle başlayan girdileri klasöre çıkarır. "../" ile klasör dışına yazma (zip slip) engellenir.</summary>
        private static int OnEkliGirdileriCikar(ZipArchive zip, string onEk, string hedefKlasor)
        {
            string kok = Path.GetFullPath(hedefKlasor).TrimEnd('\\') + "\\";
            Directory.CreateDirectory(kok);
            int adet = 0;

            foreach (ZipArchiveEntry e in zip.Entries)
            {
                if (!e.FullName.StartsWith(onEk, StringComparison.Ordinal) || e.FullName.EndsWith("/", StringComparison.Ordinal)) continue;

                string goreli = e.FullName.Substring(onEk.Length).Replace('/', '\\');
                string yol = Path.GetFullPath(Path.Combine(kok, goreli));
                if (!yol.StartsWith(kok, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Geçersiz yedek girdisi: " + e.FullName);

                Directory.CreateDirectory(Path.GetDirectoryName(yol));
                GirdiyiDosyayaCikar(e, yol);
                adet++;
            }
            return adet;
        }

        private static void GirdiyiDosyayaCikar(ZipArchiveEntry e, string yol)
        {
            using (Stream s = e.Open())
            using (var f = new FileStream(yol, FileMode.Create, FileAccess.Write, FileShare.None))
                s.CopyTo(f);
            try { File.SetLastWriteTime(yol, e.LastWriteTime.LocalDateTime); } catch { }
        }

        #endregion

        #region 9 - Ayarların (yazıcı, SQL sunucu) yedeğe girmesi

        // Şifreler bilinçli olarak yedeğe konmaz (DPAPI ile bu bilgisayara bağlıdır, başka yerde çözülemez).
        private static readonly string[] YedeklenenAyarlar = { "YaziciNormalZarf", "YaziciCokluZarf", "YaziciManuelEtiket", "SqlSunucu", "SqlVeritabani", "SqlKullanici" };

        private static Dictionary<string, string> AyarlariDisaAktar()
        {
            var d = new Dictionary<string, string>();
            try
            {
                foreach (string ad in YedeklenenAyarlar)
                    d[ad] = Convert.ToString(Properties.Settings.Default[ad]) ?? "";
            }
            catch { }
            return d;
        }

        private static void AyarlariIceAktar(Dictionary<string, string> d)
        {
            if (d == null || d.Count == 0) return;
            try
            {
                foreach (string ad in YedeklenenAyarlar)
                {
                    string deger;
                    if (d.TryGetValue(ad, out deger) && !string.IsNullOrEmpty(deger)) Properties.Settings.Default[ad] = deger;
                }
                Properties.Settings.Default.Save();
            }
            catch (Exception ex) { Gunluk.Yaz("Yedekleme", "Ayarlar geri yüklenemedi", ex.Message); }
        }

        #endregion

        #region 10 - Yönetim sekmesi paneli

        private void YonetimSekmesineYedeklemeUIEkle()
        {
            TabPage sekme = tabPrintSettings.TabPages.Cast<TabPage>().FirstOrDefault(t => t.Text == "Yönetim");
            if (sekme == null) return;

            var pnl = new Panel { Dock = DockStyle.Bottom, Height = 92, BackColor = Tema.Grafit };
            Tema.HaricTut(pnl);

            var lblBaslik = new Label { Text = "🛡️  YEDEKLEME VE KURTARMA", ForeColor = Color.White, BackColor = Tema.Grafit, Font = Tema.Yazi(10f, true), AutoSize = true, Location = new Point(14, 10) };
            lblYedekDurum = new Label { ForeColor = Color.FromArgb(203, 213, 225), BackColor = Tema.Grafit, Font = Tema.Yazi(9f), AutoSize = true, Location = new Point(250, 12) };
            Tema.HaricTut(lblBaslik);
            Tema.HaricTut(lblYedekDurum);

            Button btnYedekAl = YedekButonu("💾  Şimdi Yedek Al", Tema.Basari, 14);
            Button btnYedekler = YedekButonu("♻️  Yedekler / Geri Yükle", Tema.Uyari, 214);
            Button btnAyarlar = YedekButonu("⚙️  Yedek Ayarları", Tema.Bilgi, 414);
            Button btnKlasor = YedekButonu("📂  Klasörü Aç", Tema.Cyan, 614);

            btnYedekAl.Click += async (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(yedekAyar.AnaKlasor)) { YedekAyarlariPenceresiniAc(); return; }
                btnYedekAl.Enabled = false;
                btnYedekAl.Text = "⏳  Yedek alınıyor…";
                try
                {
                    string yol = await YedekAlAsync();
                    Bildirim.Goster("Yedek alındı ve doğrulandı", Path.GetFileName(yol), BildirimTuru.Basari, 6000);
                }
                catch (Exception ex)
                {
                    YedeklemeHatasiniKaydet(ex);
                    MessageBox.Show("Yedek alınamadı. Önceki yedekler etkilenmedi.\n\n" + ex.Message, "Yedekleme Hatası", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally
                {
                    btnYedekAl.Enabled = true;
                    btnYedekAl.Text = "💾  Şimdi Yedek Al";
                }
            };

            btnYedekler.Click += (s, e) =>
            {
                if (!AktifOturumTamYetkiliMi()) { MessageBox.Show("Geri yükleme yalnızca tam yetkili yönetici tarafından yapılabilir.", "Erişim Engellendi", MessageBoxButtons.OK, MessageBoxIcon.Stop); return; }
                YedeklerPenceresiniAc();
            };

            btnAyarlar.Click += (s, e) =>
            {
                if (!AktifOturumTamYetkiliMi()) { MessageBox.Show("Yedek ayarlarını yalnızca tam yetkili yönetici değiştirebilir.", "Erişim Engellendi", MessageBoxButtons.OK, MessageBoxIcon.Stop); return; }
                YedekAyarlariPenceresiniAc();
            };

            btnKlasor.Click += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(yedekAyar.AnaKlasor) || !Directory.Exists(yedekAyar.AnaKlasor)) { MessageBox.Show("Yedek klasörü seçilmemiş veya şu an erişilemiyor.", "Klasör Yok", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                System.Diagnostics.Process.Start("explorer.exe", yedekAyar.AnaKlasor);
            };

            pnl.Controls.AddRange(new Control[] { lblBaslik, lblYedekDurum, btnYedekAl, btnYedekler, btnAyarlar, btnKlasor });
            sekme.Controls.Add(pnl);
            YedekDurumunuGuncelle();
        }

        private static Button YedekButonu(string metin, Color renk, int x)
        {
            var b = new Button { Text = metin, BackColor = renk, ForeColor = Color.White, Location = new Point(x, 42), Size = new Size(190, 38), FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Font = Tema.Yazi(9.5f, true) };
            b.FlatAppearance.BorderSize = 0;
            Tema.ButonStil(b);
            Tema.HaricTut(b);
            return b;
        }

        private void YedekDurumunuGuncelle()
        {
            if (lblYedekDurum == null || lblYedekDurum.IsDisposed) return;

            if (string.IsNullOrWhiteSpace(yedekAyar.AnaKlasor))
            {
                lblYedekDurum.ForeColor = Color.FromArgb(253, 186, 116);
                lblYedekDurum.Text = "⚠  Yedek klasörü seçilmedi: OTOMATİK YEDEK KAPALI";
                return;
            }

            lblYedekDurum.ForeColor = Color.FromArgb(203, 213, 225);
            lblYedekDurum.Text = "Son yedek: " + GoreceZaman(sonYedekZamani)
                + "   ·   Her " + yedekAyar.AralikSaat + " saatte bir" + (yedekAyar.KapanistaYedekAl ? " + kapanışta" : "")
                + "   ·   " + yedekAyar.AnaKlasor
                + (string.IsNullOrWhiteSpace(yedekAyar.IkinciKlasor) ? "" : "   +   2. kopya: " + yedekAyar.IkinciKlasor);
        }

        #endregion

        #region 11 - Yedek ayarları penceresi

        private void YedekAyarlariPenceresiniAc()
        {
            using (var f = new Form { Text = "Yedek Ayarları", StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ClientSize = new Size(620, 400), BackColor = Tema.Kart, Font = Tema.Yazi(9.5f) })
            {
                int y = 18;
                Func<string, Label> etiket = t => { var l = new Label { Text = t, AutoSize = true, Location = new Point(20, y + 4), Font = Tema.Yazi(9.5f, true) }; f.Controls.Add(l); return l; };

                etiket("Ana yedek klasörü (zorunlu):");
                var txtAna = new TextBox { ReadOnly = true, Text = yedekAyar.AnaKlasor, Location = new Point(20, y + 28), Width = 470 };
                var btnAna = new Button { Text = "Seç…", Location = new Point(500, y + 26), Size = new Size(100, 28) };
                f.Controls.Add(txtAna); f.Controls.Add(btnAna);

                y += 70;
                etiket("İkinci kopya klasörü (isteğe bağlı: harici disk, flash, ağ klasörü):");
                var txtIkinci = new TextBox { ReadOnly = true, Text = yedekAyar.IkinciKlasor, Location = new Point(20, y + 28), Width = 360 };
                var btnIkinci = new Button { Text = "Seç…", Location = new Point(390, y + 26), Size = new Size(100, 28) };
                var btnIkinciSil = new Button { Text = "Kaldır", Location = new Point(500, y + 26), Size = new Size(100, 28) };
                f.Controls.Add(txtIkinci); f.Controls.Add(btnIkinci); f.Controls.Add(btnIkinciSil);

                y += 78;
                etiket("Otomatik yedek aralığı (saat):");
                var nudAralik = new NumericUpDown { Minimum = 1, Maximum = 24, Value = yedekAyar.AralikSaat, Location = new Point(300, y), Width = 70 };
                f.Controls.Add(nudAralik);

                y += 36;
                var chkKapanis = new CheckBox { Text = "Program kapanırken de yedek al (son yedek 30 dk'dan eskiyse)", Checked = yedekAyar.KapanistaYedekAl, AutoSize = true, Location = new Point(20, y) };
                f.Controls.Add(chkKapanis);

                y += 40;
                etiket("Saklama: en yeni");
                var nudSon = new NumericUpDown { Minimum = 3, Maximum = 200, Value = yedekAyar.SonYedekAdedi, Location = new Point(150, y), Width = 60 };
                var l1 = new Label { Text = "yedek  +  son", AutoSize = true, Location = new Point(215, y + 4) };
                var nudGun = new NumericUpDown { Minimum = 0, Maximum = 365, Value = yedekAyar.GunlukSaklaGun, Location = new Point(310, y), Width = 60 };
                var l2 = new Label { Text = "gün (günde 1)  +  son", AutoSize = true, Location = new Point(375, y + 4) };
                var nudAy = new NumericUpDown { Minimum = 0, Maximum = 120, Value = yedekAyar.AylikSaklaAy, Location = new Point(20, y + 30), Width = 60 };
                var l3 = new Label { Text = "ay (ayda 1). Bunların dışındaki eski yedekler otomatik silinir.", AutoSize = true, Location = new Point(85, y + 34) };
                f.Controls.AddRange(new Control[] { nudSon, l1, nudGun, l2, nudAy, l3 });

                var btnKaydet = new Button { Text = "Kaydet", BackColor = Tema.Vurgu, ForeColor = Color.White, Location = new Point(380, 344), Size = new Size(110, 38) };
                var btnIptal = new Button { Text = "İptal", Location = new Point(500, 344), Size = new Size(100, 38), DialogResult = DialogResult.Cancel };
                f.Controls.Add(btnKaydet); f.Controls.Add(btnIptal);
                f.CancelButton = btnIptal;

                Func<string, string> klasorSec = baslangic =>
                {
                    using (var fbd = new FolderBrowserDialog { Description = "Yedeklerin kaydedileceği klasörü seçin", ShowNewFolderButton = true })
                    {
                        if (!string.IsNullOrWhiteSpace(baslangic) && Directory.Exists(baslangic)) fbd.SelectedPath = baslangic;
                        return fbd.ShowDialog(f) == DialogResult.OK ? fbd.SelectedPath : null;
                    }
                };

                btnAna.Click += (s, e) => { string k = klasorSec(txtAna.Text); if (k != null) txtAna.Text = k; };
                btnIkinci.Click += (s, e) => { string k = klasorSec(txtIkinci.Text); if (k != null) txtIkinci.Text = k; };
                btnIkinciSil.Click += (s, e) => txtIkinci.Text = "";

                btnKaydet.Click += (s, e) =>
                {
                    string hata = YedekKlasoruHatasi(txtAna.Text, true) ?? YedekKlasoruHatasi(txtIkinci.Text, false);
                    if (hata == null && !string.IsNullOrWhiteSpace(txtIkinci.Text) && AyniKlasorMu(txtAna.Text, txtIkinci.Text))
                        hata = "İkinci kopya klasörü ana klasörle aynı olamaz.";
                    if (hata != null) { MessageBox.Show(f, hata, "Geçersiz Klasör", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

                    yedekAyar.AnaKlasor = txtAna.Text.Trim();
                    yedekAyar.IkinciKlasor = txtIkinci.Text.Trim();
                    yedekAyar.AralikSaat = (int)nudAralik.Value;
                    yedekAyar.KapanistaYedekAl = chkKapanis.Checked;
                    yedekAyar.SonYedekAdedi = (int)nudSon.Value;
                    yedekAyar.GunlukSaklaGun = (int)nudGun.Value;
                    yedekAyar.AylikSaklaAy = (int)nudAy.Value;
                    YedekAyarlariniKaydet();
                    Gunluk.Yaz("Yedekleme", "Yedek ayarları değiştirildi", yedekAyar.AnaKlasor + (string.IsNullOrEmpty(yedekAyar.IkinciKlasor) ? "" : " + " + yedekAyar.IkinciKlasor));

                    sonYedekZamani = SonBasariliYedekZamani();
                    YedekDurumunuGuncelle();
                    f.DialogResult = DialogResult.OK;
                };

                if (f.ShowDialog(this) == DialogResult.OK && !YedekleriListele(yedekAyar.AnaKlasor).Any())
                {
                    if (MessageBox.Show("Bu klasörde henüz yedek yok. İlk yedeği şimdi alalım mı?", "İlk Yedek", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        IlkYedegiAl();
                }
            }
        }

        private async void IlkYedegiAl()
        {
            try
            {
                Bildirim.Goster("Yedek alınıyor…", "Veriler sıkıştırılıp doğrulanıyor.", BildirimTuru.Bilgi, 3000);
                string yol = await YedekAlAsync();
                Bildirim.Goster("İlk yedek alındı", Path.GetFileName(yol), BildirimTuru.Basari, 6000);
            }
            catch (Exception ex)
            {
                YedeklemeHatasiniKaydet(ex);
                MessageBox.Show("Yedek alınamadı:\n\n" + ex.Message, "Yedekleme Hatası", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>Klasör geçerliyse null, değilse kullanıcıya gösterilecek hata metni döner.</summary>
        private string YedekKlasoruHatasi(string klasor, bool zorunlu)
        {
            if (string.IsNullOrWhiteSpace(klasor)) return zorunlu ? "Ana yedek klasörü seçilmelidir." : null;

            string masaustu = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            if (AltKlasorMu(klasor, anaVeriKlasoru) || AltKlasorMu(anaVeriKlasoru, klasor))
                return "Yedek klasörü programın kendi veri klasörünün (AppData\\TamgaApp) içinde veya üstünde olamaz.";
            foreach (string k in YedeklenenMasaustuKlasorleri)
                if (AltKlasorMu(klasor, Path.Combine(masaustu, k)))
                    return "Yedek klasörü yedeklenen bir klasörün (" + k + ") içinde olamaz.";

            try { KlasorYazmaKontrolu(klasor); }
            catch (Exception ex) { return "Bu klasöre yazılamıyor:\n" + klasor + "\n\n" + ex.Message; }
            return null;
        }

        #endregion

        #region 12 - Yedekler ve geri yükleme penceresi

        private void YedeklerPenceresiniAc()
        {
            using (var f = new Form { Text = "Yedekler ve Geri Yükleme", StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(820, 520), MinimumSize = new Size(700, 420), BackColor = Tema.Kart, Font = Tema.Yazi(9.5f) })
            {
                var lblUst = new Label { Dock = DockStyle.Top, Height = 44, Padding = new Padding(12, 12, 12, 0), Font = Tema.Yazi(9.5f), ForeColor = Tema.SolukMetin };
                var dgv = new DataGridView
                {
                    Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
                    SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                    BackgroundColor = Color.White, BorderStyle = BorderStyle.None
                };
                dgv.Columns.Add("Tarih", "Tarih");
                dgv.Columns.Add("Tur", "Tür");
                dgv.Columns.Add("Boyut", "Boyut");
                dgv.Columns.Add("Konum", "Konum");
                dgv.Columns.Add("Yol", "Yol");
                dgv.Columns["Yol"].Visible = false;

                var pnlAlt = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 58, Padding = new Padding(8), FlowDirection = FlowDirection.LeftToRight };
                Func<string, Color, Button> buton = (t, r) => { var b = new Button { Text = t, BackColor = r, ForeColor = Color.White, Size = new Size(150, 38), Margin = new Padding(4) }; pnlAlt.Controls.Add(b); return b; };
                Button btnGeri = buton("♻️ Geri Yükle", Tema.Uyari);
                Button btnDogrula = buton("✔ Doğrula", Tema.Vurgu);
                Button btnDisaridan = buton("📁 Başka Yedek Seç…", Tema.Bilgi);
                Button btnGoster = buton("📂 Klasörde Göster", Tema.Cyan);
                var lblDurum = new Label { AutoSize = true, Margin = new Padding(10, 14, 0, 0), ForeColor = Tema.SolukMetin };
                pnlAlt.Controls.Add(lblDurum);

                f.Controls.Add(dgv);
                f.Controls.Add(pnlAlt);
                f.Controls.Add(lblUst);

                Action listele = () =>
                {
                    dgv.Rows.Clear();
                    var liste = YedekleriListele(yedekAyar.AnaKlasor, "Ana")
                        .Concat(YedekleriListele(yedekAyar.IkinciKlasor, "2. kopya"))
                        .Concat(YedekleriListele(GeriYuklemeOncesiKlasoru, "Yerel"))
                        .OrderByDescending(y => y.Tarih).ToList();
                    foreach (YedekBilgisi y in liste)
                        dgv.Rows.Add(y.Tarih.ToString("dd.MM.yyyy  HH:mm:ss"), YedekTuruAdi(y.Tur), BoyutYaz(y.Boyut), y.Konum, y.Yol);
                    lblUst.Text = liste.Count + " yedek   ·   Ana: " + (string.IsNullOrWhiteSpace(yedekAyar.AnaKlasor) ? "(seçilmedi)" : yedekAyar.AnaKlasor)
                        + (string.IsNullOrWhiteSpace(yedekAyar.IkinciKlasor) ? "" : "   ·   2. kopya: " + yedekAyar.IkinciKlasor);
                };

                Func<string> seciliYol = () => dgv.SelectedRows.Count == 0 ? null : Convert.ToString(dgv.SelectedRows[0].Cells["Yol"].Value);
                Action<bool> kilitle = k => { foreach (Control c in pnlAlt.Controls) if (c is Button) c.Enabled = !k; dgv.Enabled = !k; f.UseWaitCursor = k; };

                btnDogrula.Click += async (s, e) =>
                {
                    string yol = seciliYol();
                    if (yol == null) return;
                    kilitle(true); lblDurum.Text = "Doğrulanıyor…";
                    try
                    {
                        YedekManifesti m = await Task.Run(() => YedekDosyasiniDogrula(yol, true));
                        lblDurum.Text = "";
                        MessageBox.Show(f, "Yedek SAĞLAM.\n\n" + ManifestOzeti(m), "Doğrulama Başarılı", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        lblDurum.Text = "";
                        MessageBox.Show(f, "Bu yedek KULLANILAMAZ:\n\n" + ex.Message, "Doğrulama Başarısız", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    finally { kilitle(false); }
                };

                btnGoster.Click += (s, e) =>
                {
                    string yol = seciliYol();
                    if (yol != null && File.Exists(yol)) System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + yol + "\"");
                };

                Func<string, Task> geriYukle = async yol =>
                {
                    YedekManifesti m;
                    try { m = await Task.Run(() => { using (var fs = File.OpenRead(yol)) using (var z = new ZipArchive(fs, ZipArchiveMode.Read, false, Encoding.UTF8)) return ManifestiOku(z); }); }
                    catch (Exception ex) { MessageBox.Show(f, "Yedek okunamadı:\n\n" + ex.Message, "Hata", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
                    if (m == null) { MessageBox.Show(f, "Bu dosya yeni biçim bir TamgaApp yedeği değil (manifest.json yok).", "Geçersiz Yedek", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

                    bool appData, masaustu;
                    if (!GeriYuklemeOnayiAl(f, m, out appData, out masaustu)) return;

                    kilitle(true);
                    try
                    {
                        await GeriYukleAsync(yol, appData, masaustu, t => lblDurum.Text = t);
                        Gunluk.Yaz("Yedekleme", "Yedekten geri yüklendi", Path.GetFileName(yol) + (appData ? " [program verisi]" : "") + (masaustu ? " [masaüstü klasörleri]" : ""));
                        MessageBox.Show(f, "Geri yükleme tamamlandı.\n\nGeri yüklemeden önceki hâl ayrıca yedeklendi (\"Geri yükleme öncesi\").\n\nProgram şimdi yeniden başlatılacak.",
                            "Geri Yükleme Başarılı", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        Application.Restart();
                        Environment.Exit(0);
                    }
                    catch (Exception ex)
                    {
                        YedeklemeHatasiniKaydet(ex);
                        lblDurum.Text = "";
                        MessageBox.Show(f, "Geri yükleme tamamlanamadı. Mevcut veriler korunuyor.\n\n" + ex.Message, "Geri Yükleme Hatası", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    finally { kilitle(false); }
                };

                btnGeri.Click += async (s, e) =>
                {
                    string yol = seciliYol();
                    if (yol == null) { MessageBox.Show(f, "Listeden bir yedek seçin.", "Seçim Yok", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                    await geriYukle(yol);
                };

                btnDisaridan.Click += async (s, e) =>
                {
                    using (var ofd = new OpenFileDialog { Filter = "TamgaApp yedeği (*.zip)|*.zip", Title = "Geri yüklenecek yedek dosyasını seçin" })
                        if (ofd.ShowDialog(f) == DialogResult.OK) await geriYukle(ofd.FileName);
                };

                listele();
                f.ShowDialog(this);
            }
        }

        private bool GeriYuklemeOnayiAl(IWin32Window sahip, YedekManifesti m, out bool appData, out bool masaustu)
        {
            appData = false; masaustu = false;
            bool masaustuVar = m.Dosyalar.Any(d => d.Yol.StartsWith("Masaustu/", StringComparison.Ordinal));

            using (var f = new Form { Text = "Geri Yükleme Onayı", StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ClientSize = new Size(520, 330), BackColor = Tema.Kart, Font = Tema.Yazi(9.5f) })
            {
                var lbl = new Label { Text = ManifestOzeti(m), Location = new Point(20, 16), Size = new Size(480, 110) };
                var chkApp = new CheckBox { Text = "Program verileri (veritabanı, kullanıcılar, firmalar, şablonlar, ayarlar)", Checked = true, AutoSize = true, Location = new Point(20, 134) };
                var chkMas = new CheckBox { Text = "Masaüstü klasörleri (yarım/tamamlanan sevkiyatlar, raporlar, sayımlar)", Checked = masaustuVar, Enabled = masaustuVar, AutoSize = true, Location = new Point(20, 162) };
                var lblUyari = new Label
                {
                    Text = "Seçilen bölümler yedekteki hâline döner; bu yedekten SONRA yapılan değişiklikler o bölümlerde kaybolur. " +
                           "Önlem olarak mevcut hâl önce otomatik yedeklenir.",
                    ForeColor = Tema.Tehlike, Location = new Point(20, 196), Size = new Size(480, 54)
                };
                var btnTamam = new Button { Text = "Geri Yükle", BackColor = Tema.Uyari, ForeColor = Color.White, Location = new Point(280, 270), Size = new Size(120, 40), DialogResult = DialogResult.OK };
                var btnIptal = new Button { Text = "Vazgeç", Location = new Point(410, 270), Size = new Size(90, 40), DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { lbl, chkApp, chkMas, lblUyari, btnTamam, btnIptal });
                f.AcceptButton = btnIptal; // Enter yanlışlıkla geri yükleme başlatmasın
                f.CancelButton = btnIptal;

                Version yedekSurum, kurulu;
                if (Version.TryParse(m.Surum ?? "", out yedekSurum) && Version.TryParse(Guncelleme.KuruluSurum, out kurulu) && yedekSurum > kurulu)
                    lblUyari.Text += "\n⚠ Bu yedek programın daha YENİ bir sürümüyle (" + m.Surum + ") alınmış.";

                if (f.ShowDialog(sahip) != DialogResult.OK) return false;
                appData = chkApp.Checked;
                masaustu = chkMas.Checked;
                if (!appData && !masaustu) return false;
            }

            return MessageBox.Show(sahip, "Son onay: geri yükleme başlatılsın mı?", "Geri Yükleme", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private static string ManifestOzeti(YedekManifesti m)
        {
            return "Tarih: " + m.Tarih.ToString("dd.MM.yyyy HH:mm:ss")
                + "\nTür: " + YedekTuruAdi(m.Tur)
                + "\nProgram sürümü: " + m.Surum
                + "\nBilgisayar / kullanıcı: " + m.Bilgisayar + " / " + m.Kullanici
                + "\nDosya sayısı: " + m.Dosyalar.Count + "  (" + BoyutYaz(m.Dosyalar.Sum(d => d.Boyut)) + ")"
                + (m.Atlananlar.Count > 0 ? "\nAtlanan (kilitli) dosya: " + m.Atlananlar.Count : "");
        }

        #endregion

        #region 13 - Yardımcılar

        private void YedeklemeHatasiniKaydet(Exception ex)
        {
            AdminTraceYaz("HATA", "Yedekleme", ex.GetType().Name + ": " + ex.Message);
            try
            {
                yedekAyar.SonHata = DateTime.Now.ToString("dd.MM.yyyy HH:mm") + " " + ex.Message;
                YedekAyarlariniKaydet();
                Directory.CreateDirectory(anaVeriKlasoru);
                File.AppendAllText(Path.Combine(anaVeriKlasoru, "YedeklemeHatalari.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " - " + ex + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }

        private static string YedekTuruAdi(string tur)
        {
            switch (tur)
            {
                case "Otomatik": return "Otomatik";
                case "Elle": return "Elle";
                case "Kapanis": return "Kapanış";
                case "GeriYuklemeOncesi": return "Geri yükleme öncesi";
                default: return tur ?? "";
            }
        }

        private static string BoyutYaz(long bayt)
        {
            if (bayt >= 1024L * 1024 * 1024) return (bayt / 1024d / 1024 / 1024).ToString("0.0") + " GB";
            if (bayt >= 1024L * 1024) return (bayt / 1024d / 1024).ToString("0.0") + " MB";
            return Math.Max(1, bayt / 1024) + " KB";
        }

        private static string DosyaOzeti(string yol)
        {
            using (var sha = SHA256.Create())
            using (var s = new FileStream(yol, FileMode.Open, FileAccess.Read, FileShare.Read))
                return OzetHex(sha.ComputeHash(s));
        }

        private static string OzetHex(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            foreach (byte x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        private static string TamYol(string yol)
        {
            return Path.GetFullPath(yol).TrimEnd('\\', '/');
        }

        private static bool AyniKlasorMu(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
            return string.Equals(TamYol(a), TamYol(b), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>alt, ust ile aynı ya da onun içindeyse true.</summary>
        private static bool AltKlasorMu(string alt, string ust)
        {
            if (string.IsNullOrWhiteSpace(alt) || string.IsNullOrWhiteSpace(ust)) return false;
            string a = TamYol(alt), u = TamYol(ust);
            return string.Equals(a, u, StringComparison.OrdinalIgnoreCase) || a.StartsWith(u + "\\", StringComparison.OrdinalIgnoreCase);
        }

        private static void KlasorKopyalaBasit(string kaynak, string hedef)
        {
            Directory.CreateDirectory(hedef);
            foreach (string d in Directory.GetFiles(kaynak)) File.Copy(d, Path.Combine(hedef, Path.GetFileName(d)), true);
            foreach (string k in Directory.GetDirectories(kaynak)) KlasorKopyalaBasit(k, Path.Combine(hedef, Path.GetFileName(k)));
        }

        private static void DosyaSessizSil(string yol)
        {
            try { if (!string.IsNullOrEmpty(yol) && File.Exists(yol)) File.Delete(yol); } catch { }
        }

        private static void DizinSessizSil(string yol)
        {
            try { if (!string.IsNullOrEmpty(yol) && Directory.Exists(yol)) Directory.Delete(yol, true); } catch { }
        }

        #endregion
    }
}
