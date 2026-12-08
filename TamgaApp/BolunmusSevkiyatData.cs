using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TamgaApp
{
    #region 📋 1. MODELLER

    /// <summary>Bir veya birkaç sipariş belgesinin parça parça sevk edilme planı.</summary>
    public class BolunmusPlan
    {
        public int Id { get; set; }
        public string MusteriAdi { get; set; }
        public string SevkMusteri { get; set; }
        /// <summary>Virgülle ayrılmış belge numaraları (Örn: "1001, 1002").</summary>
        public string BelgeNolar { get; set; }
        /// <summary>Boş bırakılırsa kayıt anı yazılır.</summary>
        public DateTime OlusturmaTarihi { get; set; }
        public string Durum { get; set; } = BolunmusSevkiyatData.PlanAktif;
        public string Notlar { get; set; }
        public List<BolunmusSevkiyat> Sevkiyatlar { get; set; } = new List<BolunmusSevkiyat>();
    }

    /// <summary>Planın tek bir sevkiyat (araç/gönderim) parçası.</summary>
    public class BolunmusSevkiyat
    {
        public int Id { get; set; }
        public int PlanId { get; set; }
        public int SiraNo { get; set; }
        public DateTime? PlanTarihi { get; set; }
        public string Notlar { get; set; }
        public string Durum { get; set; } = BolunmusSevkiyatData.SevkiyatBekliyor;
        public DateTime? GonderimTarihi { get; set; }
        public List<BolunmusKalem> Kalemler { get; set; } = new List<BolunmusKalem>();
    }

    /// <summary>Bir sevkiyatta gönderilmesi planlanan malzeme satırı.</summary>
    public class BolunmusKalem
    {
        public int Id { get; set; }
        public int SevkiyatId { get; set; }
        public string BelgeNo { get; set; }
        public string MalzemeKodu { get; set; }
        public string MalzemeAdi { get; set; }
        public string Aciklama { get; set; }
        public int PlanAdet { get; set; }
        public int GonderilenAdet { get; set; }
    }

    #endregion

    // =========================================================================================

    /// <summary>
    /// Bölünmüş Sevkiyat özelliğinin veritabanı (SQLite) işlemlerini yürütür.
    /// </summary>
    public static class BolunmusSevkiyatData
    {
        #region 🏷️ 2. DURUM DEĞERLERİ

        public const string PlanAktif = "Aktif";
        public const string PlanArsiv = "Arsiv";
        public const string SevkiyatBekliyor = "Bekliyor";
        public const string SevkiyatGonderildi = "Gonderildi";

        private const string TarihBicimi = "yyyy-MM-dd HH:mm:ss";

        #endregion

        // =========================================================================================

        #region 💾 3. PLAN KAYDETME, GÜNCELLEME VE SİLME

        /// <summary>
        /// Yeni planı sevkiyatları ve kalemleriyle birlikte tek transaction'da kaydeder.
        /// Başarılı olursa nesnelerdeki Id alanları doldurulur ve yeni plan Id'si döner.
        /// </summary>
        public static int PlanKaydet(BolunmusPlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));

            using (var conn = DbHelper.GetConnection())
            {
                conn.Open();
                using (var tx = conn.BeginTransaction())
                {
                    // Id'ler yalnızca Commit başarılı olursa nesnelere yazılır.
                    var idAtamalari = new List<Action>();
                    DateTime olusturma = plan.OlusturmaTarihi == default(DateTime) ? DateTime.Now : plan.OlusturmaTarihi;
                    int planId;

                    using (var cmd = Komut(conn, tx, @"INSERT INTO BolunmusPlanlar (MusteriAdi, SevkMusteri, BelgeNolar, OlusturmaTarihi, Durum, Notlar)
                                                       VALUES (@musteri, @sevk, @belgeler, @tarih, @durum, @notlar);
                                                       SELECT last_insert_rowid();"))
                    {
                        PlanParametreleri(cmd, plan);
                        cmd.Parameters.AddWithValue("@tarih", TarihYaz(olusturma));
                        planId = Convert.ToInt32(cmd.ExecuteScalar());
                    }
                    idAtamalari.Add(() => { plan.Id = planId; plan.OlusturmaTarihi = olusturma; });

                    foreach (var sevkiyat in plan.Sevkiyatlar)
                    {
                        int sevkiyatId = SevkiyatEkle(conn, tx, planId, sevkiyat);
                        idAtamalari.Add(() => { sevkiyat.Id = sevkiyatId; sevkiyat.PlanId = planId; });

                        foreach (var kalem in sevkiyat.Kalemler)
                        {
                            int kalemId = KalemEkle(conn, tx, sevkiyatId, kalem);
                            idAtamalari.Add(() => { kalem.Id = kalemId; kalem.SevkiyatId = sevkiyatId; });
                        }
                    }

                    tx.Commit();
                    idAtamalari.ForEach(a => a());
                    return planId;
                }
            }
        }

        /// <summary>
        /// Planı, verilen nesnenin son hâline eşitler (tek transaction): Id'si olan satırlar güncellenir,
        /// Id'si 0 olanlar eklenir, nesnede artık bulunmayanlar silinir. Mevcut Id'ler korunur.
        /// Nesne PlanGetir ile alınmış eksiksiz plan olmalıdır. OlusturmaTarihi değiştirilmez.
        /// </summary>
        public static void PlanGuncelle(BolunmusPlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));

            using (var conn = DbHelper.GetConnection())
            {
                conn.Open();
                using (var tx = conn.BeginTransaction())
                {
                    var idAtamalari = new List<Action>();

                    using (var cmd = Komut(conn, tx, @"UPDATE BolunmusPlanlar
                                                       SET MusteriAdi=@musteri, SevkMusteri=@sevk, BelgeNolar=@belgeler, Durum=@durum, Notlar=@notlar
                                                       WHERE Id=@id;"))
                    {
                        PlanParametreleri(cmd, plan);
                        cmd.Parameters.AddWithValue("@id", plan.Id);
                        if (cmd.ExecuteNonQuery() == 0)
                            throw new InvalidOperationException("Güncellenecek plan bulunamadı. Id: " + plan.Id);
                    }

                    // Silinecekleri belirlemek için kayıtlı Id'ler ve nesnede kalanlar baştan alınır.
                    var kalanSevkiyatlar = new HashSet<int>(plan.Sevkiyatlar.Select(s => s.Id));
                    var kalanKalemler = new HashSet<int>(plan.Sevkiyatlar.SelectMany(s => s.Kalemler).Select(k => k.Id));
                    var eskiSevkiyatlar = IdListesi(conn, tx, "SELECT Id FROM BolunmusSevkiyatlar WHERE PlanId=@planId;", plan.Id);
                    var eskiKalemler = IdListesi(conn, tx, @"SELECT Id FROM BolunmusKalemler
                                                             WHERE SevkiyatId IN (SELECT Id FROM BolunmusSevkiyatlar WHERE PlanId=@planId);", plan.Id);

                    foreach (var sevkiyat in plan.Sevkiyatlar)
                    {
                        int sevkiyatId = sevkiyat.Id;
                        if (sevkiyatId == 0) sevkiyatId = SevkiyatEkle(conn, tx, plan.Id, sevkiyat);
                        else SevkiyatSatiriGuncelle(conn, tx, plan.Id, sevkiyat);
                        idAtamalari.Add(() => { sevkiyat.Id = sevkiyatId; sevkiyat.PlanId = plan.Id; });

                        foreach (var kalem in sevkiyat.Kalemler)
                        {
                            int kalemId = kalem.Id;
                            if (kalemId == 0) kalemId = KalemEkle(conn, tx, sevkiyatId, kalem);
                            else KalemSatiriGuncelle(conn, tx, plan.Id, sevkiyatId, kalem);
                            idAtamalari.Add(() => { kalem.Id = kalemId; kalem.SevkiyatId = sevkiyatId; });
                        }
                    }

                    // Silme en sonda: kaldırılan sevkiyattan başkasına taşınan kalemler korunur.
                    foreach (int id in eskiKalemler.Where(x => !kalanKalemler.Contains(x)))
                        Calistir(conn, tx, "DELETE FROM BolunmusKalemler WHERE Id=@id;", id);
                    foreach (int id in eskiSevkiyatlar.Where(x => !kalanSevkiyatlar.Contains(x)))
                        Calistir(conn, tx, "DELETE FROM BolunmusSevkiyatlar WHERE Id=@id;", id);

                    tx.Commit();
                    idAtamalari.ForEach(a => a());
                }
            }
        }

        /// <summary>Planı, bağlı sevkiyat ve kalemleriyle birlikte kalıcı olarak siler.</summary>
        public static void PlanSil(int planId)
        {
            using (var conn = DbHelper.GetConnection())
            {
                conn.Open();
                using (var tx = conn.BeginTransaction())
                {
                    Calistir(conn, tx, @"DELETE FROM BolunmusKalemler
                                         WHERE SevkiyatId IN (SELECT Id FROM BolunmusSevkiyatlar WHERE PlanId=@id);", planId);
                    Calistir(conn, tx, "DELETE FROM BolunmusSevkiyatlar WHERE PlanId=@id;", planId);
                    Calistir(conn, tx, "DELETE FROM BolunmusPlanlar WHERE Id=@id;", planId);
                    tx.Commit();
                }
            }
        }

        #endregion

        // =========================================================================================

        #region 🔍 4. PLAN OKUMA VE SORGULAMA

        /// <summary>Aktif planları sevkiyat ve kalemleriyle birlikte, en yeniden eskiye getirir.</summary>
        public static List<BolunmusPlan> AktifPlanlariGetir()
        {
            return PlanlariOku("Durum=@deger", PlanAktif);
        }

        /// <summary>Arşivlenmiş planları sevkiyat ve kalemleriyle birlikte, en yeniden eskiye getirir.</summary>
        public static List<BolunmusPlan> ArsivPlanlariGetir()
        {
            return PlanlariOku("Durum=@deger", PlanArsiv);
        }

        /// <summary>Planı sevkiyat ve kalemleriyle getirir; bulunamazsa null döner.</summary>
        public static BolunmusPlan PlanGetir(int id)
        {
            return PlanlariOku("Id=@deger", id).FirstOrDefault();
        }

        /// <summary>Belge numarası aktif planlardan birinde (plan başlığında veya kalemlerinde) geçiyor mu?</summary>
        public static bool BelgeAktifPlandaMi(string belgeNo)
        {
            string aranan = (belgeNo ?? string.Empty).Trim();
            return aranan.Length > 0 && AktifPlandakiBelgeler().Contains(aranan);
        }

        /// <summary>Aktif planlarda (plan başlığında veya kalemlerinde) geçen tüm belge numaraları.</summary>
        public static HashSet<string> AktifPlandakiBelgeler()
        {
            // Tam eşleşme için parçalanır: "100" araması "1001" belgesiyle eşleşmemeli.
            return new HashSet<string>(
                AktifPlanlariGetir()
                    .SelectMany(p => (p.BelgeNolar ?? string.Empty).Split(',')
                        .Concat(p.Sevkiyatlar.SelectMany(s => s.Kalemler).Select(k => k.BelgeNo ?? string.Empty)))
                    .Select(b => b.Trim())
                    .Where(b => b.Length > 0),
                StringComparer.Ordinal);
        }

        #endregion

        // =========================================================================================

        #region 🔄 5. DURUM VE ADET GÜNCELLEMELERİ

        /// <summary>
        /// Sevkiyatı 'Bekliyor' veya 'Gonderildi' yapar. 'Gonderildi' için gönderim tarihi (verilmezse şu an) yazılır,
        /// 'Bekliyor' için tarih temizlenir. Sevkiyat bulunamazsa false döner.
        /// </summary>
        public static bool SevkiyatDurumGuncelle(int sevkiyatId, string durum, DateTime? gonderimTarihi = null)
        {
            if (durum != SevkiyatBekliyor && durum != SevkiyatGonderildi)
                throw new ArgumentException("Geçersiz sevkiyat durumu: " + durum, nameof(durum));

            DateTime? tarih = durum == SevkiyatGonderildi ? gonderimTarihi ?? DateTime.Now : (DateTime?)null;

            using (var conn = DbHelper.GetConnection())
            {
                conn.Open();
                using (var cmd = Komut(conn, null, "UPDATE BolunmusSevkiyatlar SET Durum=@durum, GonderimTarihi=@tarih WHERE Id=@id;"))
                {
                    cmd.Parameters.AddWithValue("@durum", durum);
                    cmd.Parameters.AddWithValue("@tarih", TarihYaz(tarih));
                    cmd.Parameters.AddWithValue("@id", sevkiyatId);
                    return cmd.ExecuteNonQuery() > 0;
                }
            }
        }

        /// <summary>Kalemin gönderilen adedini yazar (üzerine ekleme yapmaz). Kalem bulunamazsa false döner.</summary>
        public static bool GonderilenAdetGuncelle(int kalemId, int gonderilenAdet)
        {
            if (gonderilenAdet < 0)
                throw new ArgumentOutOfRangeException(nameof(gonderilenAdet), "Gönderilen adet negatif olamaz.");

            using (var conn = DbHelper.GetConnection())
            {
                conn.Open();
                using (var cmd = Komut(conn, null, "UPDATE BolunmusKalemler SET GonderilenAdet=@adet WHERE Id=@id;"))
                {
                    cmd.Parameters.AddWithValue("@adet", gonderilenAdet);
                    cmd.Parameters.AddWithValue("@id", kalemId);
                    return cmd.ExecuteNonQuery() > 0;
                }
            }
        }

        /// <summary>Planı arşive kaldırır. Plan bulunamazsa false döner.</summary>
        public static bool PlaniArsivle(int planId)
        {
            using (var conn = DbHelper.GetConnection())
            {
                conn.Open();
                using (var cmd = Komut(conn, null, "UPDATE BolunmusPlanlar SET Durum=@durum WHERE Id=@id;"))
                {
                    cmd.Parameters.AddWithValue("@durum", PlanArsiv);
                    cmd.Parameters.AddWithValue("@id", planId);
                    return cmd.ExecuteNonQuery() > 0;
                }
            }
        }

        #endregion

        // =========================================================================================

        #region ⚙️ 6. YARDIMCI METOTLAR

        private static List<BolunmusPlan> PlanlariOku(string kosul, object deger)
        {
            // 'kosul' yalnızca bu sınıftaki sabit metinlerden gelir; değer her zaman parametredir.
            var planlar = new List<BolunmusPlan>();
            var planSozlugu = new Dictionary<int, BolunmusPlan>();
            var sevkiyatSozlugu = new Dictionary<int, BolunmusSevkiyat>();

            using (var conn = DbHelper.GetConnection())
            {
                conn.Open();
                // Üç sorgunun aynı anlık görüntüyü okuması için tek transaction kullanılır.
                using (var tx = conn.BeginTransaction())
                {
                    using (var cmd = Komut(conn, tx, $@"SELECT Id, MusteriAdi, SevkMusteri, BelgeNolar, OlusturmaTarihi, Durum, Notlar
                                                        FROM BolunmusPlanlar WHERE {kosul}
                                                        ORDER BY OlusturmaTarihi DESC, Id DESC;"))
                    {
                        cmd.Parameters.AddWithValue("@deger", deger);
                        using (var r = cmd.ExecuteReader())
                        {
                            while (r.Read())
                            {
                                var plan = new BolunmusPlan
                                {
                                    Id = r.GetInt32(0),
                                    MusteriAdi = Metin(r, 1),
                                    SevkMusteri = Metin(r, 2),
                                    BelgeNolar = Metin(r, 3),
                                    OlusturmaTarihi = TarihOku(r, 4) ?? default(DateTime),
                                    Durum = Metin(r, 5),
                                    Notlar = Metin(r, 6)
                                };
                                planlar.Add(plan);
                                planSozlugu.Add(plan.Id, plan);
                            }
                        }
                    }

                    using (var cmd = Komut(conn, tx, $@"SELECT Id, PlanId, SiraNo, PlanTarihi, Notlar, Durum, GonderimTarihi
                                                        FROM BolunmusSevkiyatlar
                                                        WHERE PlanId IN (SELECT Id FROM BolunmusPlanlar WHERE {kosul})
                                                        ORDER BY SiraNo, Id;"))
                    {
                        cmd.Parameters.AddWithValue("@deger", deger);
                        using (var r = cmd.ExecuteReader())
                        {
                            while (r.Read())
                            {
                                var sevkiyat = new BolunmusSevkiyat
                                {
                                    Id = r.GetInt32(0),
                                    PlanId = r.GetInt32(1),
                                    SiraNo = Sayi(r, 2),
                                    PlanTarihi = TarihOku(r, 3),
                                    Notlar = Metin(r, 4),
                                    Durum = Metin(r, 5),
                                    GonderimTarihi = TarihOku(r, 6)
                                };
                                planSozlugu[sevkiyat.PlanId].Sevkiyatlar.Add(sevkiyat);
                                sevkiyatSozlugu.Add(sevkiyat.Id, sevkiyat);
                            }
                        }
                    }

                    using (var cmd = Komut(conn, tx, $@"SELECT Id, SevkiyatId, BelgeNo, MalzemeKodu, MalzemeAdi, Aciklama, PlanAdet, GonderilenAdet
                                                        FROM BolunmusKalemler
                                                        WHERE SevkiyatId IN (SELECT Id FROM BolunmusSevkiyatlar
                                                                             WHERE PlanId IN (SELECT Id FROM BolunmusPlanlar WHERE {kosul}))
                                                        ORDER BY Id;"))
                    {
                        cmd.Parameters.AddWithValue("@deger", deger);
                        using (var r = cmd.ExecuteReader())
                        {
                            while (r.Read())
                            {
                                var kalem = new BolunmusKalem
                                {
                                    Id = r.GetInt32(0),
                                    SevkiyatId = r.GetInt32(1),
                                    BelgeNo = Metin(r, 2),
                                    MalzemeKodu = Metin(r, 3),
                                    MalzemeAdi = Metin(r, 4),
                                    Aciklama = Metin(r, 5),
                                    PlanAdet = Sayi(r, 6),
                                    GonderilenAdet = Sayi(r, 7)
                                };
                                sevkiyatSozlugu[kalem.SevkiyatId].Kalemler.Add(kalem);
                            }
                        }
                    }
                }
            }
            return planlar;
        }

        private static int SevkiyatEkle(SqliteConnection conn, SqliteTransaction tx, int planId, BolunmusSevkiyat s)
        {
            using (var cmd = Komut(conn, tx, @"INSERT INTO BolunmusSevkiyatlar (PlanId, SiraNo, PlanTarihi, Notlar, Durum, GonderimTarihi)
                                               VALUES (@planId, @sira, @planTarihi, @notlar, @durum, @gonderim);
                                               SELECT last_insert_rowid();"))
            {
                SevkiyatParametreleri(cmd, planId, s);
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        private static void SevkiyatSatiriGuncelle(SqliteConnection conn, SqliteTransaction tx, int planId, BolunmusSevkiyat s)
        {
            using (var cmd = Komut(conn, tx, @"UPDATE BolunmusSevkiyatlar
                                               SET SiraNo=@sira, PlanTarihi=@planTarihi, Notlar=@notlar, Durum=@durum, GonderimTarihi=@gonderim
                                               WHERE Id=@id AND PlanId=@planId;"))
            {
                SevkiyatParametreleri(cmd, planId, s);
                cmd.Parameters.AddWithValue("@id", s.Id);
                if (cmd.ExecuteNonQuery() == 0)
                    throw new InvalidOperationException("Sevkiyat bu planda bulunamadı. Id: " + s.Id);
            }
        }

        private static int KalemEkle(SqliteConnection conn, SqliteTransaction tx, int sevkiyatId, BolunmusKalem k)
        {
            using (var cmd = Komut(conn, tx, @"INSERT INTO BolunmusKalemler (SevkiyatId, BelgeNo, MalzemeKodu, MalzemeAdi, Aciklama, PlanAdet, GonderilenAdet)
                                               VALUES (@sevkiyatId, @belge, @kod, @ad, @aciklama, @plan, @gonderilen);
                                               SELECT last_insert_rowid();"))
            {
                KalemParametreleri(cmd, sevkiyatId, k);
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        private static void KalemSatiriGuncelle(SqliteConnection conn, SqliteTransaction tx, int planId, int sevkiyatId, BolunmusKalem k)
        {
            // Kalem aynı planın başka bir sevkiyatına taşınabilir; başka plana ait kaleme dokunulmaz.
            using (var cmd = Komut(conn, tx, @"UPDATE BolunmusKalemler
                                               SET SevkiyatId=@sevkiyatId, BelgeNo=@belge, MalzemeKodu=@kod, MalzemeAdi=@ad,
                                                   Aciklama=@aciklama, PlanAdet=@plan, GonderilenAdet=@gonderilen
                                               WHERE Id=@id AND SevkiyatId IN (SELECT Id FROM BolunmusSevkiyatlar WHERE PlanId=@planId);"))
            {
                KalemParametreleri(cmd, sevkiyatId, k);
                cmd.Parameters.AddWithValue("@id", k.Id);
                cmd.Parameters.AddWithValue("@planId", planId);
                if (cmd.ExecuteNonQuery() == 0)
                    throw new InvalidOperationException("Kalem bu planda bulunamadı. Id: " + k.Id);
            }
        }

        private static void PlanParametreleri(SqliteCommand cmd, BolunmusPlan p)
        {
            cmd.Parameters.AddWithValue("@musteri", p.MusteriAdi ?? string.Empty);
            cmd.Parameters.AddWithValue("@sevk", p.SevkMusteri ?? string.Empty);
            cmd.Parameters.AddWithValue("@belgeler", p.BelgeNolar ?? string.Empty);
            cmd.Parameters.AddWithValue("@durum", p.Durum ?? PlanAktif);
            cmd.Parameters.AddWithValue("@notlar", p.Notlar ?? string.Empty);
        }

        private static void SevkiyatParametreleri(SqliteCommand cmd, int planId, BolunmusSevkiyat s)
        {
            cmd.Parameters.AddWithValue("@planId", planId);
            cmd.Parameters.AddWithValue("@sira", s.SiraNo);
            cmd.Parameters.AddWithValue("@planTarihi", TarihYaz(s.PlanTarihi));
            cmd.Parameters.AddWithValue("@notlar", s.Notlar ?? string.Empty);
            cmd.Parameters.AddWithValue("@durum", s.Durum ?? SevkiyatBekliyor);
            cmd.Parameters.AddWithValue("@gonderim", TarihYaz(s.GonderimTarihi));
        }

        private static void KalemParametreleri(SqliteCommand cmd, int sevkiyatId, BolunmusKalem k)
        {
            cmd.Parameters.AddWithValue("@sevkiyatId", sevkiyatId);
            cmd.Parameters.AddWithValue("@belge", k.BelgeNo ?? string.Empty);
            cmd.Parameters.AddWithValue("@kod", k.MalzemeKodu ?? string.Empty);
            cmd.Parameters.AddWithValue("@ad", k.MalzemeAdi ?? string.Empty);
            cmd.Parameters.AddWithValue("@aciklama", k.Aciklama ?? string.Empty);
            cmd.Parameters.AddWithValue("@plan", k.PlanAdet);
            cmd.Parameters.AddWithValue("@gonderilen", k.GonderilenAdet);
        }

        private static SqliteCommand Komut(SqliteConnection conn, SqliteTransaction tx, string sql)
        {
            var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            return cmd;
        }

        private static void Calistir(SqliteConnection conn, SqliteTransaction tx, string sql, int id)
        {
            using (var cmd = Komut(conn, tx, sql))
            {
                cmd.Parameters.AddWithValue("@id", id);
                cmd.ExecuteNonQuery();
            }
        }

        private static List<int> IdListesi(SqliteConnection conn, SqliteTransaction tx, string sql, int planId)
        {
            var list = new List<int>();
            using (var cmd = Komut(conn, tx, sql))
            {
                cmd.Parameters.AddWithValue("@planId", planId);
                using (var r = cmd.ExecuteReader())
                    while (r.Read()) list.Add(r.GetInt32(0));
            }
            return list;
        }

        private static string Metin(SqliteDataReader r, int i) => r.IsDBNull(i) ? "" : r.GetString(i);

        private static int Sayi(SqliteDataReader r, int i) => r.IsDBNull(i) ? 0 : r.GetInt32(i);

        // Tarihler kültürden bağımsız yazılır; böylece Windows bölge ayarı değişse de okunur ve doğru sıralanır.
        private static object TarihYaz(DateTime? tarih) =>
            tarih.HasValue ? (object)tarih.Value.ToString(TarihBicimi, CultureInfo.InvariantCulture) : DBNull.Value;

        private static DateTime? TarihOku(SqliteDataReader r, int i)
        {
            if (r.IsDBNull(i)) return null;
            return DateTime.TryParseExact(r.GetString(i), TarihBicimi, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime t)
                ? t : (DateTime?)null;
        }

        #endregion
    }
}
