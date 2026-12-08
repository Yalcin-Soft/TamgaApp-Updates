using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace TamgaApp
{
    /// <summary>
    /// Sevkiyat Plan ekranındaki "BÖLÜNMÜŞ" alt sekmesi. Kontroller tasarımcıda değil burada oluşturulur.
    /// </summary>
    public partial class MainForm
    {
        #region 🧱 ALANLAR VE MODELLER

        private TabPage tabBolunmus;
        private ComboBox cmbBolunmusMusteri;
        private CheckedListBox clbBolunmusBelge;
        private TreeView tvBolunmusPlanlar;

        private static readonly Color BolunmusBekliyorRengi = Color.FromArgb(254, 240, 138);   // sarı
        private static readonly Color BolunmusGonderildiRengi = Color.FromArgb(187, 247, 208); // yeşil

        /// <summary>Belge listesindeki tek satır.</summary>
        private class BolunmusBelgeOgesi
        {
            public string BelgeNo;
            public bool Bolunmus;
            public override string ToString() => Bolunmus ? BelgeNo + " (Bölünmüş)" : BelgeNo;
        }

        #endregion

        #region 🏗️ SEKME KURULUMU (MainForm_Load içinden, ModernArayuzuKur'dan önce çağrılır)

        private void BolunmusSekmesiniKur()
        {
            if (tabControl2 == null || tabBolunmus != null) return;

            tabBolunmus = new TabPage { Name = "tabBolunmus", Text = "BÖLÜNMÜŞ", UseVisualStyleBackColor = true, Padding = new Padding(3) };

            var yerlesim = new TableLayoutPanel { Name = "tlpBolunmus", Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(4) };
            yerlesim.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            yerlesim.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            yerlesim.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
            yerlesim.RowStyles.Add(new RowStyle(SizeType.Percent, 65));
            yerlesim.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));

            // 1. Müşteri seçimi
            var musteriSatiri = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
            musteriSatiri.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
            musteriSatiri.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var etiket = new Label { Text = "Müşteri", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = Tema.Yazi(9f, true), ForeColor = Tema.Metin };
            cmbBolunmusMusteri = new ComboBox { Name = "cmbBolunmusMusteri", DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right };
            cmbBolunmusMusteri.SelectedIndexChanged += (s, e) => BolunmusMusteriSecildi();
            musteriSatiri.Controls.Add(etiket, 0, 0);
            musteriSatiri.Controls.Add(cmbBolunmusMusteri, 1, 0);

            // 2. Açık belgeler
            clbBolunmusBelge = new CheckedListBox { Name = "clbBolunmusBelge", Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
            clbBolunmusBelge.ItemCheck += (s, e) =>
            {
                // Aktif planda olan belge işaretlenemez.
                if (((BolunmusBelgeOgesi)clbBolunmusBelge.Items[e.Index]).Bolunmus) e.NewValue = CheckState.Unchecked;
            };

            // 3. Plan ağacı
            tvBolunmusPlanlar = new TreeView { Name = "tvBolunmusPlanlar", Dock = DockStyle.Fill, HideSelection = false };
            tvBolunmusPlanlar.NodeMouseClick += tvBolunmusPlanlar_NodeMouseClick;

            // 4. Butonlar
            var butonSatiri = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = new Padding(0) };
            for (int i = 0; i < 5; i++) butonSatiri.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
            butonSatiri.Controls.Add(BolunmusButonu("btnBolunmusBol", "Böl (Yeni Plan)", Tema.Vurgu, btnBolunmusBol_Click), 0, 0);
            butonSatiri.Controls.Add(BolunmusButonu("btnBolunmusDuzenle", "Düzenle", SystemColors.Control, btnBolunmusDuzenle_Click), 1, 0);
            butonSatiri.Controls.Add(BolunmusButonu("btnBolunmusSil", "Sil", Tema.Tehlike, btnBolunmusSil_Click), 2, 0);
            butonSatiri.Controls.Add(BolunmusButonu("btnBolunmusGetir", "Getir", SystemColors.Control, btnBolunmusGetir_Click), 3, 0);
            butonSatiri.Controls.Add(BolunmusButonu("btnBolunmusArsiv", "Arşiv", SystemColors.Control, btnBolunmusArsiv_Click), 4, 0);

            yerlesim.Controls.Add(musteriSatiri, 0, 0);
            yerlesim.Controls.Add(clbBolunmusBelge, 0, 1);
            yerlesim.Controls.Add(tvBolunmusPlanlar, 0, 2);
            yerlesim.Controls.Add(butonSatiri, 0, 3);
            tabBolunmus.Controls.Add(yerlesim);
            tabControl2.TabPages.Add(tabBolunmus);

            // Sipariş listesi başka işlemlerle de değişebildiği için sekmeye her girişte tazelenir.
            tabControl2.SelectedIndexChanged += (s, e) => { if (tabControl2.SelectedTab == tabBolunmus) BolunmusEkraniniYenile(); };

            BolunmusSevkiyatAkisiniBagla();
            BolunmusEkraniniYenile();
        }

        private static Button BolunmusButonu(string ad, string metin, Color renk, EventHandler tiklama)
        {
            var b = new Button { Name = ad, Text = metin, BackColor = renk, Dock = DockStyle.Fill, Margin = new Padding(1), Font = Tema.Yazi(9f, true) };
            b.Click += tiklama;
            return b;
        }

        #endregion

        #region 🔄 LİSTELERİ DOLDURMA

        /// <summary>Müşteri listesini, belge listesini ve plan ağacını yeniler; seçim ve işaretler korunur.</summary>
        private void BolunmusEkraniniYenile()
        {
            if (tabBolunmus == null) return;
            try
            {
                string seciliMusteri = cmbBolunmusMusteri.SelectedItem as string;
                var isaretliler = new HashSet<string>(clbBolunmusBelge.CheckedItems.Cast<BolunmusBelgeOgesi>().Select(o => o.BelgeNo));

                cmbBolunmusMusteri.Items.Clear();
                cmbBolunmusMusteri.Items.AddRange(BolunmusSiparisSatirlari()
                    .Select(r => r["MusteriAdi"].ToString().Trim())
                    .Where(m => m.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(m => m)
                    .ToArray());

                clbBolunmusBelge.Items.Clear();
                if (seciliMusteri != null) cmbBolunmusMusteri.SelectedItem = seciliMusteri; // belge listesini de doldurur

                for (int i = 0; i < clbBolunmusBelge.Items.Count; i++)
                    if (isaretliler.Contains(((BolunmusBelgeOgesi)clbBolunmusBelge.Items[i]).BelgeNo))
                        clbBolunmusBelge.SetItemChecked(i, true);

                BolunmusAgaciDoldur();
            }
            catch (Exception ex) { BolunmusHataGoster("Bölünmüş sevkiyat ekranı yenilenemedi", ex); }
        }

        private IEnumerable<DataRow> BolunmusSiparisSatirlari()
        {
            // İlk "Yenile"den önce tabloda sütun yoktur.
            if (dtTumSiparisler == null || !dtTumSiparisler.Columns.Contains("MusteriAdi")) return Enumerable.Empty<DataRow>();
            return dtTumSiparisler.Rows.Cast<DataRow>();
        }

        private void BolunmusMusteriSecildi()
        {
            try
            {
                clbBolunmusBelge.Items.Clear();
                string musteri = cmbBolunmusMusteri.SelectedItem as string;
                if (musteri == null) return;

                var bolunmusler = BolunmusSevkiyatData.AktifPlandakiBelgeler();
                var belgeler = BolunmusSiparisSatirlari()
                    .Where(r => r["MusteriAdi"].ToString().Trim().Equals(musteri, StringComparison.OrdinalIgnoreCase))
                    .Select(r => r["BelgeNo"].ToString().Trim())
                    .Where(b => b.Length > 0)
                    .Distinct();

                foreach (string belge in belgeler)
                    clbBolunmusBelge.Items.Add(new BolunmusBelgeOgesi { BelgeNo = belge, Bolunmus = bolunmusler.Contains(belge) });
            }
            catch (Exception ex) { BolunmusHataGoster("Belgeler listelenemedi", ex); }
        }

        /// <summary>Aktif planları Müşteri > Plan > Sevkiyat olarak ağaca dizer.</summary>
        private void BolunmusAgaciDoldur()
        {
            int? seciliPlanId = BolunmusSeciliPlan()?.Id;
            var planlar = BolunmusSevkiyatData.AktifPlanlariGetir();

            tvBolunmusPlanlar.BeginUpdate();
            try
            {
                tvBolunmusPlanlar.Nodes.Clear();
                TreeNode secilecek = null;

                foreach (var grup in planlar.GroupBy(p => (p.MusteriAdi ?? "").Trim(), StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key))
                {
                    var musteriDugumu = tvBolunmusPlanlar.Nodes.Add(grup.Key.Length > 0 ? grup.Key : "(Müşterisiz)");
                    foreach (var plan in grup)
                    {
                        var planDugumu = musteriDugumu.Nodes.Add(plan.BelgeNolar + " - " + BolunmusTarih(plan.OlusturmaTarihi)
                            + (bolunmusFarklar.ContainsKey(plan.Id) ? " ⚠" : ""));
                        planDugumu.Tag = plan;
                        if (plan.Id == seciliPlanId) secilecek = planDugumu;

                        foreach (var sevkiyat in plan.Sevkiyatlar)
                        {
                            bool gonderildi = sevkiyat.Durum == BolunmusSevkiyatData.SevkiyatGonderildi;
                            var dugum = planDugumu.Nodes.Add(sevkiyat.SiraNo + ". Sevkiyat - "
                                + (sevkiyat.PlanTarihi.HasValue ? BolunmusTarih(sevkiyat.PlanTarihi.Value) : "Tarihsiz")
                                + " - " + (gonderildi ? "Gönderildi" : "Bekliyor"));
                            dugum.Tag = sevkiyat;
                            dugum.BackColor = gonderildi ? BolunmusGonderildiRengi : BolunmusBekliyorRengi;
                            dugum.ForeColor = Tema.Metin;
                        }
                    }
                }

                tvBolunmusPlanlar.ExpandAll();
                tvBolunmusPlanlar.SelectedNode = secilecek;
                if (secilecek != null) secilecek.EnsureVisible();
                else if (tvBolunmusPlanlar.Nodes.Count > 0) tvBolunmusPlanlar.Nodes[0].EnsureVisible();
            }
            finally { tvBolunmusPlanlar.EndUpdate(); }
        }

        private static string BolunmusTarih(DateTime tarih) => tarih.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

        /// <summary>Ağaçta seçili plan; sevkiyat seçiliyse bağlı olduğu plan. Müşteri seçiliyse null.</summary>
        private BolunmusPlan BolunmusSeciliPlan()
        {
            TreeNode dugum = tvBolunmusPlanlar?.SelectedNode;
            if (dugum == null) return null;
            return dugum.Tag as BolunmusPlan ?? dugum.Parent?.Tag as BolunmusPlan;
        }

        #endregion

        #region 🔘 BUTON İŞLEMLERİ

        private void btnBolunmusBol_Click(object sender, EventArgs e)
        {
            try
            {
                string musteri = cmbBolunmusMusteri.SelectedItem as string;
                var belgeler = clbBolunmusBelge.CheckedItems.Cast<BolunmusBelgeOgesi>().Select(o => o.BelgeNo).ToList();
                if (musteri == null || belgeler.Count == 0)
                {
                    MessageBox.Show("Lütfen müşteri seçip bölünecek belgeleri işaretleyin.", "Bölünmüş Sevkiyat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                string sevkMusteri = dtTumSiparisler.Columns.Contains("SevkMusteri")
                    ? BolunmusSiparisSatirlari()
                        .Where(r => belgeler.Contains(r["BelgeNo"].ToString().Trim()))
                        .Select(r => r["SevkMusteri"].ToString().Trim())
                        .FirstOrDefault(m => m.Length > 0)
                    : null;

                BolmePlaniniAc(new BolunmusPlan { MusteriAdi = musteri, SevkMusteri = sevkMusteri, BelgeNolar = string.Join(", ", belgeler) });
            }
            catch (Exception ex) { BolunmusHataGoster("Bölme planı açılamadı", ex); }
        }

        private void btnBolunmusDuzenle_Click(object sender, EventArgs e)
        {
            try
            {
                var secili = BolunmusSeciliPlan();
                if (secili == null)
                {
                    MessageBox.Show("Lütfen ağaçtan düzenlenecek planı seçin.", "Bölünmüş Sevkiyat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                // Bakiyeler sipariş listesinden gelir; liste yüklenmeden düzenleme açılmaz.
                if (!BolunmusSiparisSatirlari().Any())
                {
                    MessageBox.Show("Güncel bakiyeler için önce \"Yenile\" ile açık siparişleri çekin.", "Bölünmüş Sevkiyat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                var plan = BolunmusSevkiyatData.PlanGetir(secili.Id);
                if (plan == null) { BolunmusEkraniniYenile(); return; }
                if (BolunmusPlanEkrandaMi(plan)) return;
                BolmePlaniniAc(plan);
            }
            catch (Exception ex) { BolunmusHataGoster("Plan düzenlemeye açılamadı", ex); }
        }

        private void BolmePlaniniAc(BolunmusPlan plan)
        {
            using (var form = new BolmePlanForm(plan, dtTumSiparisler))
            {
                if (form.ShowDialog(this) != DialogResult.OK) return;
                BolunmusFarkGuncelle(BolunmusSevkiyatData.AktifPlanlariGetir()
                    .FirstOrDefault(p => plan.Id > 0 ? p.Id == plan.Id : p.BelgeNolar == plan.BelgeNolar), BolunmusErpBakiyeleri());
                BolunmusEkraniniYenile();
            }
        }

        private void btnBolunmusSil_Click(object sender, EventArgs e)
        {
            try
            {
                var secili = BolunmusSeciliPlan();
                if (secili == null)
                {
                    MessageBox.Show("Lütfen ağaçtan silinecek planı seçin.", "Bölünmüş Sevkiyat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                // Ağaç eskimiş olabilir: karar veritabanındaki güncel hâle göre verilir.
                var plan = BolunmusSevkiyatData.PlanGetir(secili.Id);
                if (plan == null) { BolunmusEkraniniYenile(); return; }

                if (BolunmusPlanEkrandaMi(plan)) return;

                if (!BolunmusPlanSilinebilirMi(plan))
                {
                    MessageBox.Show("Bu planda gönderilmiş sevkiyat var, silinemez.", "Silinemez", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    BolunmusEkraniniYenile();
                    return;
                }

                var onay = MessageBox.Show(
                    $"{plan.MusteriAdi}\n{plan.BelgeNolar}\n\nBu plan ve içindeki {plan.Sevkiyatlar.Count} sevkiyat kalıcı olarak silinsin mi?",
                    "Planı Sil", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (onay != DialogResult.Yes) return;

                BolunmusSevkiyatData.PlanSil(plan.Id);
                Gunluk.Yaz("Sevkiyat", "Bölünmüş sevkiyat planı silindi", plan.MusteriAdi + " | " + plan.BelgeNolar);
                BolunmusEkraniniYenile();
            }
            catch (Exception ex) { BolunmusHataGoster("Plan silinemedi", ex); }
        }

        private static bool BolunmusPlanSilinebilirMi(BolunmusPlan plan)
        {
            return plan.Sevkiyatlar.All(s => s.Durum != BolunmusSevkiyatData.SevkiyatGonderildi);
        }

        private static void BolunmusHataGoster(string baslik, Exception ex)
        {
            MessageBox.Show(baslik + ":\n" + ex.Message, "Hata", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        #endregion

        #region 🔗 SEVKİYAT AKIŞI: AKTİF SEVKİYAT VE ASKI

        /// <summary>Ekrandaki (SEVKİYAT sekmesi) bölünmüş sevkiyat; normal sevkiyatta null.</summary>
        private int? aktifBolunmusSevkiyatId;

        /// <summary>ERP bakiyesi planın altında kalan satırlar (grid'de turuncu işaretlenir).</summary>
        private readonly HashSet<string> bolunmusBakiyesiAz = new HashSet<string>();

        public partial class YarimSevkiyatHafizasi
        {
            // Normal sevkiyatta dosyaya hiç yazılmaz.
            [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
            public int? BolunmusSevkiyatId { get; set; }
        }

        private void BolunmusSevkiyatAkisiniBagla()
        {
            // Sevkiyat ekranını temizleyen her yol tabloyu boşaltır (DataSource = null).
            dgvMalzemeler.DataSourceChanged += (s, e) =>
            {
                if (dgvMalzemeler.DataSource != null) return;
                aktifBolunmusSevkiyatId = null;
                bolunmusBakiyesiAz.Clear();
            };

            dgvMalzemeler.CellFormatting += (s, e) =>
            {
                if (aktifBolunmusSevkiyatId == null || e.RowIndex < 0 || bolunmusBakiyesiAz.Count == 0) return;
                string sutun = dgvMalzemeler.Columns[e.ColumnIndex].Name;
                if (sutun != "Sipariş Adedi" && sutun != "Malzeme Kodu") return;
                if (bolunmusBakiyesiAz.Contains(BolunmusSatirAnahtari(dgvMalzemeler.Rows[e.RowIndex])))
                    e.CellStyle.BackColor = Color.Orange;
            };
        }

        /// <summary>Askı/Ambar kaydı açılmadan önce çağrılır; false dönerse kayıt açılmaz (dosyada kalır).</summary>
        private bool BolunmusHafizayiHazirla(YarimSevkiyatHafizasi hafiza)
        {
            if (hafiza.BolunmusSevkiyatId == null)
            {
                if (BolunmusKilitliMi(BolunmusHafizaBelgeleri(hafiza))) return false;
                aktifBolunmusSevkiyatId = null;
                bolunmusBakiyesiAz.Clear();
                return true;
            }

            string engel = null;
            var bulunan = BolunmusSevkiyatBul(hafiza.BolunmusSevkiyatId.Value);
            if (bulunan == null) engel = "Bu kaydın bölünmüş sevkiyat planı artık yok (silinmiş veya tamamlanmış).";
            else if (bulunan.Item2.Durum == BolunmusSevkiyatData.SevkiyatGonderildi) engel = "Bu bölünmüş sevkiyat zaten gönderilmiş.";
            else if (!BolunmusSiparisSatirlari().Any()) engel = "Önce \"Yenile\" ile açık siparişleri çekin.";
            else if (BolunmusTabloOlustur(bulunan.Item2, null, new HashSet<string>()).Rows.Cast<DataRow>().All(r => (int)r["Sipariş Adedi"] == 0))
                engel = "Bu sevkiyatın ürünleri için ERP'de açık bakiye görünmüyor.";

            if (engel != null)
            {
                HataSesCal();
                MessageBox.Show(engel, "Bölünmüş Sevkiyat Açılamadı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            aktifBolunmusSevkiyatId = hafiza.BolunmusSevkiyatId;
            return true;
        }

        private bool BolunmusAcikkenEngelle()
        {
            if (aktifBolunmusSevkiyatId == null) return false;
            MessageBox.Show("Ekranda bölünmüş bir sevkiyat açık. Başka belge eklemek için önce ekranı temizleyin veya askıya alın.",
                "Bölünmüş Sevkiyat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return true;
        }

        private bool BolunmusPlanEkrandaMi(BolunmusPlan plan)
        {
            if (aktifBolunmusSevkiyatId == null || !plan.Sevkiyatlar.Any(s => s.Id == aktifBolunmusSevkiyatId)) return false;
            MessageBox.Show("Bu planın bir sevkiyatı şu an SEVKİYAT ekranında açık. Önce o işlemi bitirin veya ekranı temizleyin.",
                "Bölünmüş Sevkiyat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return true;
        }

        private static Tuple<BolunmusPlan, BolunmusSevkiyat> BolunmusSevkiyatBul(int sevkiyatId)
        {
            foreach (var plan in BolunmusSevkiyatData.AktifPlanlariGetir())
            {
                var sevkiyat = plan.Sevkiyatlar.FirstOrDefault(s => s.Id == sevkiyatId);
                if (sevkiyat != null) return Tuple.Create(plan, sevkiyat);
            }
            return null;
        }

        #endregion

        #region 📥 SEVKİYATI EKRANA GETİRME

        private void btnBolunmusGetir_Click(object sender, EventArgs e)
        {
            try
            {
                var secili = tvBolunmusPlanlar.SelectedNode?.Tag as BolunmusSevkiyat;
                if (secili == null)
                {
                    MessageBox.Show("Lütfen ağaçtan getirilecek sevkiyatı seçin.", "Bölünmüş Sevkiyat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                var bulunan = BolunmusSevkiyatBul(secili.Id);
                if (bulunan == null || bulunan.Item2.Durum != BolunmusSevkiyatData.SevkiyatBekliyor)
                {
                    MessageBox.Show("Yalnızca \"Bekliyor\" durumundaki sevkiyat getirilebilir.", "Bölünmüş Sevkiyat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    BolunmusEkraniniYenile();
                    return;
                }
                BolunmusPlan plan = bulunan.Item1;
                BolunmusSevkiyat sevkiyat = bulunan.Item2;

                if (aktifBolunmusSevkiyatId == sevkiyat.Id && dgvMalzemeler.Rows.Count > 0)
                {
                    tabControl2.SelectedTab = tabPage17;
                    return;
                }

                if (!BolunmusSiparisSatirlari().Any())
                {
                    MessageBox.Show("Güncel bakiyeler için önce \"Yenile\" ile açık siparişleri çekin.", "Bölünmüş Sevkiyat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                var azKalanlar = new HashSet<string>();
                DataTable tablo = BolunmusTabloOlustur(sevkiyat, null, azKalanlar);
                if (tablo.Rows.Cast<DataRow>().All(r => (int)r["Sipariş Adedi"] == 0))
                {
                    MessageBox.Show("Bu sevkiyatın ürünleri için ERP'de açık bakiye görünmüyor.", "Bölünmüş Sevkiyat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (dgvMalzemeler.Rows.Count > 0)
                {
                    HataSesCal();
                    if (MessageBox.Show("SEVKİYAT ekranında açık bir sevkiyat var. Devam ederseniz oradaki okutmalar ve paletler SİLİNİR.\n\nKorumak için \"Hayır\" deyip önce askıya alın.\n\nDevam edilsin mi?",
                            "Açık Sevkiyat Var", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                        return;
                }

                BolunmusSevkEkraniniTemizle();
                aktifBolunmusSevkiyatId = sevkiyat.Id;

                // Müşteri kutusu seçilince belge listesi dolar; ardından yalnızca bu sevkiyatın belgeleri bırakılır.
                int sira = cmbMusteri.FindStringExact(plan.MusteriAdi);
                cmbMusteri.SelectedIndex = sira >= 0 ? sira : cmbMusteri.Items.Add(plan.MusteriAdi);
                txtMusteriAdi.Text = plan.MusteriAdi;
                txtSevkMusteri.Text = plan.SevkMusteri;
                BolunmusTabloyuEkranaBas(tablo, azKalanlar);
                if (cmbSevkPaletSayisi.SelectedIndex == -1 && cmbSevkPaletSayisi.Items.Count > 0) cmbSevkPaletSayisi.SelectedIndex = 0;

                tabControl2.SelectedTab = tabPage17;
                txtBarkod.Focus();
                BolunmusBakiyeUyarisi(sevkiyat);
            }
            catch (Exception ex) { BolunmusHataGoster("Sevkiyat getirilemedi", ex); }
        }

        private void BolunmusSevkEkraniniTemizle()
        {
            txtMusteriAdi.Clear();
            txtSevkMusteri.Clear();
            txtBarkod.Clear();
            clbBelgeNo.Items.Clear();
            aktifPaletBarkodlari.Clear();
            dgvMalzemeler.DataSource = null;
            dgvPaletMatrisi.Columns.Clear();
            dgvPaletMatrisi.Rows.Clear();
            cmbAktifPalet.Items.Clear();
            cmbSevkPaletSayisi.SelectedIndex = -1;
        }

        /// <summary>"Sevk Ara" / "Sipariş Ekle" bölünmüş sevkiyat açıkken çağrılırsa liste yine plandan kurulur.</summary>
        private void BolunmusTablosunuYenile(bool kullaniciIstedi)
        {
            try
            {
                var bulunan = BolunmusSevkiyatBul(aktifBolunmusSevkiyatId.Value);
                if (bulunan == null) return;

                var okutulanlar = BolunmusEkranToplami("Okutulan");
                var azKalanlar = new HashSet<string>();
                BolunmusTabloyuEkranaBas(BolunmusTabloOlustur(bulunan.Item2, okutulanlar, azKalanlar), azKalanlar);

                if (kullaniciIstedi)
                    MessageBox.Show("Bölünmüş sevkiyat açık: liste plana ve güncel bakiyeye göre yenilendi.\nNormal sevkiyat için önce ekranı temizleyin.",
                        "Bölünmüş Sevkiyat", MessageBoxButtons.OK, MessageBoxIcon.Information);
                if (kullaniciIstedi) BolunmusBakiyeUyarisi(bulunan.Item2);
            }
            catch (Exception ex) { BolunmusHataGoster("Liste yenilenemedi", ex); }
        }

        /// <summary>btnSevkAra ile aynı sütunlarda tablo üretir; "Sipariş Adedi" = Min(PlanAdet, ERP bakiyesi).</summary>
        private DataTable BolunmusTabloOlustur(BolunmusSevkiyat sevkiyat, Dictionary<string, int> okutulanlar, HashSet<string> azKalanlar)
        {
            var tablo = new DataTable();
            foreach (string ad in new[] { "Belge No", "Malzeme Kodu", "Barkod", "Malzeme Adı", "Açıklama" }) tablo.Columns.Add(ad, typeof(string));
            tablo.Columns.Add("Sipariş Adedi", typeof(int));
            tablo.Columns.Add("Okutulan", typeof(int));

            var urunler = DataAccess.GetAllUrunler();
            var bakiyeler = BolunmusErpBakiyeleri();

            foreach (var grup in sevkiyat.Kalemler.GroupBy(BolunmusKalemAnahtari))
            {
                int planAdet = grup.Sum(k => k.PlanAdet);
                if (planAdet <= 0) continue;

                var k0 = grup.First();
                int bakiye;
                bakiyeler.TryGetValue(grup.Key, out bakiye);
                int siparis = Math.Max(0, Math.Min(planAdet, bakiye));
                if (bakiye < planAdet) azKalanlar.Add(grup.Key);

                int okutulan = 0;
                okutulanlar?.TryGetValue(grup.Key, out okutulan); // paletteki gerçek adet kırpılmaz

                tablo.Rows.Add(k0.BelgeNo, k0.MalzemeKodu, BolunmusBarkodBul(urunler, k0.MalzemeKodu, k0.Aciklama), k0.MalzemeAdi, k0.Aciklama, siparis, okutulan);
            }
            return tablo;
        }

        private void BolunmusTabloyuEkranaBas(DataTable tablo, HashSet<string> azKalanlar)
        {
            bolunmusBakiyesiAz.Clear();
            bolunmusBakiyesiAz.UnionWith(azKalanlar);

            clbBelgeNo.Items.Clear();
            foreach (string belge in tablo.Rows.Cast<DataRow>().Select(r => r["Belge No"].ToString()).Distinct())
                clbBelgeNo.Items.Add(belge, true);

            dgvMalzemeler.DataSource = tablo;
            dgvMalzemeler.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            DgvMalzemeler_Renklendir(null, null);
        }

        private void BolunmusBakiyeUyarisi(BolunmusSevkiyat sevkiyat)
        {
            if (bolunmusBakiyesiAz.Count == 0) return;
            var bakiyeler = BolunmusErpBakiyeleri();
            var satirlar = sevkiyat.Kalemler.GroupBy(BolunmusKalemAnahtari)
                .Where(g => bolunmusBakiyesiAz.Contains(g.Key))
                .Select(g =>
                {
                    int bakiye;
                    bakiyeler.TryGetValue(g.Key, out bakiye);
                    return $"- {g.First().BelgeNo} / {g.First().MalzemeKodu}: Plan {g.Sum(k => k.PlanAdet)}, ERP bakiyesi {bakiye}";
                });
            HataSesCal();
            MessageBox.Show("ERP bakiyesi plandan DÜŞÜK olan ürünler var (turuncu işaretli):\n\n" + string.Join("\n", satirlar),
                "Bakiye Uyarısı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        /// <summary>btnSevkAra'daki barkod eşleştirme kuralının aynısı (önce renk, sonra yalnız kod).</summary>
        private static string BolunmusBarkodBul(List<Urun> urunler, string malzemeKodu, string renk)
        {
            renk = renk ?? "";
            var urun = urunler.FirstOrDefault(u => u.UrunKodu == malzemeKodu &&
                ((renk.IndexOf("Beyaz", StringComparison.OrdinalIgnoreCase) >= 0 && string.IsNullOrWhiteSpace(u.Renk)) ||
                u.Renk.Equals(renk, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(u.Renk) && renk.IndexOf(u.Renk.Replace("2K-", "").Replace("2N-", "").Replace("2L-", "").Replace("2C-", "").Trim(), StringComparison.OrdinalIgnoreCase) >= 0)))
                ?? urunler.FirstOrDefault(u => u.UrunKodu == malzemeKodu);

            return urun != null && !string.IsNullOrWhiteSpace(urun.Barkod) ? urun.Barkod : "BARKOD YOK";
        }

        private static string BolunmusAnahtar(string belge, string kod, string aciklama)
        {
            return (belge ?? "").Trim() + "\u001f" + (kod ?? "").Trim() + "\u001f" + (aciklama ?? "").Trim();
        }

        private static string BolunmusKalemAnahtari(BolunmusKalem k) => BolunmusAnahtar(k.BelgeNo, k.MalzemeKodu, k.Aciklama);

        private static string BolunmusSatirAnahtari(DataGridViewRow r)
        {
            return BolunmusAnahtar(r.Cells["Belge No"].Value?.ToString(), r.Cells["Malzeme Kodu"].Value?.ToString(), r.Cells["Açıklama"].Value?.ToString());
        }

        private Dictionary<string, int> BolunmusErpBakiyeleri()
        {
            return BolunmusSiparisSatirlari()
                .GroupBy(r => BolunmusAnahtar(r["BelgeNo"].ToString(), r["Malzeme"].ToString(), r["SecenekAciklamasi"].ToString()))
                .ToDictionary(g => g.Key, g => Convert.ToInt32(g.Sum(r => r["Bakiye"] == DBNull.Value ? 0m : Convert.ToDecimal(r["Bakiye"]))));
        }

        /// <summary>Ekrandaki tablonun bir sayı sütununu belge+kod+renk bazında toplar.</summary>
        private Dictionary<string, int> BolunmusEkranToplami(string sutun)
        {
            var toplam = new Dictionary<string, int>();
            foreach (DataGridViewRow r in dgvMalzemeler.Rows)
            {
                if (r.IsNewRow || r.Cells["Malzeme Kodu"].Value == null) continue;
                int adet, eski;
                int.TryParse(r.Cells[sutun].Value?.ToString(), out adet);
                string anahtar = BolunmusSatirAnahtari(r);
                toplam.TryGetValue(anahtar, out eski);
                toplam[anahtar] = eski + adet;
            }
            return toplam;
        }

        #endregion

        #region 🔫 BARKOD: BAŞKA SEVKİYATIN ÜRÜNÜ

        /// <summary>
        /// Okutulan ürün ekrandaki listede hiç yok ama aynı planın başka bir sevkiyatında varsa özel hata verir
        /// ve true döner. Normal sevkiyatta her zaman false.
        /// </summary>
        private bool BolunmusBaskaSevkiyatUyarisi(string barkod)
        {
            if (aktifBolunmusSevkiyatId == null) return false;
            try
            {
                bool listede = dgvMalzemeler.Rows.Cast<DataGridViewRow>().Any(r =>
                    r.Cells["Barkod"].Value?.ToString().Trim() == barkod || r.Cells["Malzeme Kodu"].Value?.ToString().Trim() == barkod);
                if (listede) return false;

                var bulunan = BolunmusSevkiyatBul(aktifBolunmusSevkiyatId.Value);
                if (bulunan == null) return false;

                var urunler = DataAccess.GetAllUrunler();
                var diger = bulunan.Item1.Sevkiyatlar
                    .Where(s => s.Id != aktifBolunmusSevkiyatId &&
                                s.Kalemler.Any(k => k.PlanAdet > 0 &&
                                    (k.MalzemeKodu == barkod || BolunmusBarkodBul(urunler, k.MalzemeKodu, k.Aciklama).Trim() == barkod)))
                    .OrderBy(s => s.Durum == BolunmusSevkiyatData.SevkiyatBekliyor ? 0 : 1)
                    .ThenBy(s => s.SiraNo)
                    .FirstOrDefault();
                if (diger == null) return false;

                HataSesCal();
                string tarih = diger.PlanTarihi.HasValue ? BolunmusTarih(diger.PlanTarihi.Value) : "tarihsiz";
                MessageBox.Show($"Bu ürün bu sevkiyatta YOK! ({diger.SiraNo}. sevkiyatta - {tarih})", "Yanlış Sevkiyat", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return true;
            }
            catch (Exception ex)
            {
                BolunmusHataGoster("Plan kontrol edilemedi", ex);
                return false;
            }
        }

        #endregion

        #region ✅ SEVKİ TAMAMLAMA

        /// <summary>Tam/Kısmi Sevk sırasında (ekran temizlenmeden önce) çağrılır. Kara listeye eklenecek belgeleri döner.</summary>
        private List<string> BolunmusEkrandanTamamla()
        {
            return BolunmusSevkiTamamla(aktifBolunmusSevkiyatId.Value, BolunmusEkranToplami("Okutulan"), BolunmusEkranToplami("Sipariş Adedi"));
        }

        /// <summary>Ambar toplu sevkindeki bölünmüş kayıt için; ekran yerine ambar hafızasındaki okutmalar kullanılır.</summary>
        private List<string> BolunmusAmbardanTamamla(YarimSevkiyatHafizasi hafiza)
        {
            var okutulan = new Dictionary<string, int>();
            var siparis = new Dictionary<string, int>();
            var bulunan = BolunmusSevkiyatBul(hafiza.BolunmusSevkiyatId.Value);
            if (bulunan != null)
            {
                var bakiyeler = BolunmusErpBakiyeleri();
                foreach (var g in bulunan.Item2.Kalemler.GroupBy(BolunmusKalemAnahtari))
                {
                    var k = g.First();
                    int adet, bakiye, plan = g.Sum(x => x.PlanAdet);
                    hafiza.AnaOkutulanlar.TryGetValue($"{k.BelgeNo}_{k.MalzemeKodu}_{k.Aciklama}", out adet);
                    okutulan[g.Key] = adet;
                    // ERP satırı bulunamazsa plan adedi esas alınır; eksik sessizce kaybolmasın.
                    siparis[g.Key] = bakiyeler.TryGetValue(g.Key, out bakiye) ? Math.Min(plan, bakiye) : plan;
                }
            }
            return BolunmusSevkiTamamla(hafiza.BolunmusSevkiyatId.Value, okutulan, siparis);
        }

        private List<string> BolunmusSevkiTamamla(int sevkiyatId, Dictionary<string, int> okutulan, Dictionary<string, int> siparis)
        {
            var hicbiri = new List<string>();
            try
            {
                var bulunan = BolunmusSevkiyatBul(sevkiyatId);
                if (bulunan == null || bulunan.Item2.Durum == BolunmusSevkiyatData.SevkiyatGonderildi)
                {
                    MessageBox.Show("Bölünmüş sevkiyat kaydı bulunamadı veya zaten gönderilmiş. Plan güncellenmedi, belgeler kapatılmadı.",
                        "Bölünmüş Sevkiyat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return hicbiri;
                }
                BolunmusPlan plan = bulunan.Item1;
                BolunmusSevkiyat sevkiyat = bulunan.Item2;

                BolunmusGonderildiIsaretle(sevkiyat, okutulan, siparis, DateTime.Now);
                BolunmusSevkiyatData.PlanGuncelle(plan);
                bolunmusFarklar.Remove(plan.Id); // eski bakiyeyle karşılaştırma yanıltır; sonraki "Yenile"de hesaplanır
                Gunluk.Yaz("Sevkiyat", "Bölünmüş sevkiyat gönderildi", $"{plan.MusteriAdi} | {plan.BelgeNolar} | {sevkiyat.SiraNo}. sevkiyat");

                var eksikler = sevkiyat.Kalemler.Where(k => k.PlanAdet > k.GonderilenAdet).ToList();
                if (eksikler.Count > 0)
                {
                    string liste = string.Join("\n", eksikler.Select(k => $"- {k.BelgeNo} / {k.MalzemeKodu}: {k.PlanAdet - k.GonderilenAdet} adet"));
                    if (MessageBox.Show("Eksik kalan ürünler sonraki sevkiyata aktarılsın mı?\n\n" + liste, "Eksik Ürünler",
                            MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    {
                        BolunmusEksikleriAktar(plan, sevkiyat, DateTime.Today);
                        BolunmusSevkiyatData.PlanGuncelle(plan);
                    }
                }

                List<string> biten = hicbiri;
                if (plan.Sevkiyatlar.All(s => s.Durum == BolunmusSevkiyatData.SevkiyatGonderildi))
                {
                    biten = BolunmusBitenBelgeler(plan, sevkiyat, BolunmusErpBakiyeleri());
                    BolunmusSevkiyatData.PlaniArsivle(plan.Id);
                    Gunluk.Yaz("Sevkiyat", "Bölünmüş sevkiyat planı tamamlandı", plan.MusteriAdi + " | " + plan.BelgeNolar);
                }

                BolunmusEkraniniYenile();
                return biten;
            }
            catch (Exception ex)
            {
                BolunmusHataGoster("Bölünmüş sevkiyat planı güncellenemedi (belgeler kapatılmadı)", ex);
                return hicbiri;
            }
        }

        /// <summary>
        /// Okutulanları GonderilenAdet'e yazar ve sevkiyatı 'Gonderildi' yapar. PlanAdet, ekrandaki
        /// "Sipariş Adedi"ne iner (ERP bakiyesi plandan düşükse fark artık istenmiyor sayılır).
        /// </summary>
        private static void BolunmusGonderildiIsaretle(BolunmusSevkiyat sevkiyat, Dictionary<string, int> okutulan, Dictionary<string, int> siparis, DateTime tarih)
        {
            foreach (var g in sevkiyat.Kalemler.GroupBy(BolunmusKalemAnahtari))
            {
                int okunan, istenen;
                okutulan.TryGetValue(g.Key, out okunan);
                if (!siparis.TryGetValue(g.Key, out istenen)) istenen = 0;

                bool ilk = true;
                foreach (var k in g)
                {
                    k.GonderilenAdet = ilk ? okunan : 0;
                    k.PlanAdet = ilk ? istenen : 0;
                    ilk = false;
                }
            }
            sevkiyat.Durum = BolunmusSevkiyatData.SevkiyatGonderildi;
            sevkiyat.GonderimTarihi = tarih;
        }

        /// <summary>
        /// Eksik adetleri sonraki 'Bekliyor' sevkiyata (yoksa yeni sevkiyata) TAŞIR. Gönderilen sevkiyatın
        /// PlanAdet'i gönderilene iner; aynı adet planda iki kez sayılmaz.
        /// </summary>
        private static void BolunmusEksikleriAktar(BolunmusPlan plan, BolunmusSevkiyat gonderilen, DateTime yeniTarih)
        {
            var hedef = plan.Sevkiyatlar
                .Where(s => s.Durum == BolunmusSevkiyatData.SevkiyatBekliyor && s.SiraNo > gonderilen.SiraNo)
                .OrderBy(s => s.SiraNo)
                .FirstOrDefault();
            if (hedef == null)
            {
                hedef = new BolunmusSevkiyat { SiraNo = plan.Sevkiyatlar.Max(s => s.SiraNo) + 1, PlanTarihi = yeniTarih };
                plan.Sevkiyatlar.Add(hedef);
            }

            foreach (var k in gonderilen.Kalemler.Where(x => x.PlanAdet > x.GonderilenAdet))
            {
                int eksik = k.PlanAdet - k.GonderilenAdet;
                var mevcut = hedef.Kalemler.FirstOrDefault(x => BolunmusKalemAnahtari(x) == BolunmusKalemAnahtari(k));
                if (mevcut != null) mevcut.PlanAdet += eksik;
                else hedef.Kalemler.Add(new BolunmusKalem { BelgeNo = k.BelgeNo, MalzemeKodu = k.MalzemeKodu, MalzemeAdi = k.MalzemeAdi, Aciklama = k.Aciklama, PlanAdet = eksik });
                k.PlanAdet = k.GonderilenAdet;
            }
        }

        /// <summary>
        /// Tüm sevkiyatları gönderilmiş planda tamamı biten belgeler: aktarılmamış eksiği olmayan ve ERP'deki
        /// her satırının bakiyesi SON gönderilen sevkiyatın adedini aşmayan belgeler. Önceki sevkiyatlar ERP
        /// bakiyesinden düşmüş olmalıdır; düşmediyse belge kapanmaz, açık kalır.
        /// </summary>
        private static List<string> BolunmusBitenBelgeler(BolunmusPlan plan, BolunmusSevkiyat son, Dictionary<string, int> erpBakiyeleri)
        {
            var kalemler = plan.Sevkiyatlar.SelectMany(s => s.Kalemler).ToList();
            var gonderilen = son.Kalemler.GroupBy(BolunmusKalemAnahtari).ToDictionary(g => g.Key, g => g.Sum(k => k.GonderilenAdet));
            if (erpBakiyeleri.Count == 0) return new List<string>(); // sipariş listesi yoksa doğrulanamaz

            return BolunmusPlanBelgeleri(plan)
                .Where(belge =>
                    !kalemler.Any(k => (k.BelgeNo ?? "").Trim() == belge && k.GonderilenAdet < k.PlanAdet) &&
                    erpBakiyeleri.Where(e => e.Key.StartsWith(belge + "\u001f", StringComparison.Ordinal))
                                 .All(e => { int adet; gonderilen.TryGetValue(e.Key, out adet); return e.Value <= adet; }))
                .ToList();
        }

        #endregion
        #region 🔒 GÜVENLİK KİLİTLERİ: BÖLÜNMÜŞ BELGE NORMAL AKIŞTA SEVK EDİLEMEZ

        private const string BolunmusKilitMesaji = "Bu sipariş bölünmüş! BÖLÜNMÜŞ sekmesinden ilgili sevkiyatı seçip Getir'e basın.";

        /// <summary>Belgelerden biri aktif bir plandaysa hata verir ve true döner. Aşma seçeneği yoktur.</summary>
        private bool BolunmusKilitliMi(System.Collections.IEnumerable belgeler)
        {
            try
            {
                var planli = BolunmusSevkiyatData.AktifPlandakiBelgeler();
                if (planli.Count == 0) return false;

                var kilitli = belgeler.Cast<object>().Select(b => b.ToString().Trim()).Where(planli.Contains).Distinct().ToList();
                if (kilitli.Count == 0) return false;

                HataSesCal();
                MessageBox.Show(BolunmusKilitMesaji + "\n\nBelge: " + string.Join(", ", kilitli), "Bölünmüş Sipariş",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return true;
            }
            catch (Exception ex)
            {
                // Kontrol edilemiyorsa sevke izin verilmez.
                BolunmusHataGoster("Bölünmüş sipariş kontrolü yapılamadı, işlem durduruldu", ex);
                return true;
            }
        }

        /// <summary>Ekranda kalmış normal bir sevkiyatın belgesi sonradan bölünmüş olabilir.</summary>
        private bool BolunmusEkranKilitliMi()
        {
            if (aktifBolunmusSevkiyatId != null || !dgvMalzemeler.Columns.Contains("Belge No")) return false;
            return BolunmusKilitliMi(dgvMalzemeler.Rows.Cast<DataGridViewRow>()
                .Select(r => r.Cells["Belge No"].Value?.ToString() ?? "").ToList());
        }

        private static string[] BolunmusHafizaBelgeleri(YarimSevkiyatHafizasi hafiza)
        {
            return (hafiza.BelgeNo ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>Ambar toplu çıkışında normal kayıtlardan biri bölünmüş belge içeriyorsa çıkış yapılmaz.</summary>
        private bool BolunmusAmbarKilitliMi()
        {
            var belgeler = new List<string>();
            foreach (string json in AmbarHafizasi.Values)
            {
                YarimSevkiyatHafizasi hafiza;
                try { hafiza = Newtonsoft.Json.JsonConvert.DeserializeObject<YarimSevkiyatHafizasi>(json); }
                catch (Newtonsoft.Json.JsonException) { continue; } // bozuk kayıt belge kapatamaz
                if (hafiza != null && hafiza.BolunmusSevkiyatId == null) belgeler.AddRange(BolunmusHafizaBelgeleri(hafiza));
            }
            return BolunmusKilitliMi(belgeler);
        }

        #endregion

        #region 🗄️ YENİLEME SONRASI: OTOMATİK ARŞİV VE ERP FARKLARI

        /// <summary>Plan Id'si -> bekleyen plan adedi ile ERP bakiyesi uyuşmayan kalemler.</summary>
        private readonly Dictionary<int, List<string>> bolunmusFarklar = new Dictionary<int, List<string>>();

        private static List<string> BolunmusPlanBelgeleri(BolunmusPlan plan)
        {
            return (plan.BelgeNolar ?? "").Split(',')
                .Concat(plan.Sevkiyatlar.SelectMany(s => s.Kalemler).Select(k => k.BelgeNo ?? ""))
                .Select(b => b.Trim())
                .Where(b => b.Length > 0)
                .Distinct()
                .ToList();
        }

        /// <summary>btnSiparisYenile_Click başarıyla bitince çağrılır.</summary>
        private void BolunmusYenileSonrasi()
        {
            try
            {
                // Ev Modu sahte veri yükler; gerçek planlar buna bakılarak arşivlenmez.
                var arsivlenen = EvModuAktif ? new List<string>() : BolunmusBitenPlanlariArsivle();

                bolunmusFarklar.Clear();
                var bakiyeler = BolunmusErpBakiyeleri();
                foreach (var plan in BolunmusSevkiyatData.AktifPlanlariGetir())
                    BolunmusFarkGuncelle(plan, bakiyeler);

                BolunmusEkraniniYenile();

                if (arsivlenen.Count > 0)
                    MessageBox.Show("Şu bölünmüş sevkiyat planları arşive kaldırıldı:\n\n" + string.Join("\n", arsivlenen),
                        "Bölünmüş Sevkiyat", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { BolunmusHataGoster("Bölünmüş sevkiyat planları kontrol edilemedi", ex); }
        }

        private List<string> BolunmusBitenPlanlariArsivle()
        {
            var acikBelgeler = new HashSet<string>(BolunmusSiparisSatirlari().Select(r => r["BelgeNo"].ToString().Trim()));
            var arsivlenen = new List<string>();

            foreach (var plan in BolunmusSevkiyatData.AktifPlanlariGetir())
            {
                // Ekranda açık olan sevkiyatın planı elinden alınmaz.
                if (plan.Sevkiyatlar.Any(s => s.Id == aktifBolunmusSevkiyatId)) continue;

                bool hepsiGonderildi = plan.Sevkiyatlar.Count > 0 && plan.Sevkiyatlar.All(s => s.Durum == BolunmusSevkiyatData.SevkiyatGonderildi);
                // Sorgu hiç satır döndürmediyse bu "belgeler kapandı" sayılmaz.
                bool belgelerKapanmis = acikBelgeler.Count > 0 && !BolunmusPlanBelgeleri(plan).Any(acikBelgeler.Contains);
                if (!hepsiGonderildi && !belgelerKapanmis) continue;

                BolunmusSevkiyatData.PlaniArsivle(plan.Id);
                string neden = hepsiGonderildi ? "tüm sevkiyatlar gönderildi" : "belgeler açık siparişlerde yok";
                Gunluk.Yaz("Sevkiyat", "Bölünmüş sevkiyat planı otomatik arşivlendi", $"{plan.MusteriAdi} | {plan.BelgeNolar} | {neden}");
                arsivlenen.Add($"- {plan.MusteriAdi} / {plan.BelgeNolar} ({neden})");
            }
            return arsivlenen;
        }

        private void BolunmusFarkGuncelle(BolunmusPlan plan, Dictionary<string, int> erpBakiyeleri)
        {
            if (plan == null) return;
            bolunmusFarklar.Remove(plan.Id);
            if (erpBakiyeleri.Count == 0) return;

            var belgeler = BolunmusPlanBelgeleri(plan);
            var adlar = new Dictionary<string, string>(); // anahtar -> "Malzeme Adı Renk"
            foreach (var k in plan.Sevkiyatlar.SelectMany(s => s.Kalemler))
                adlar[BolunmusKalemAnahtari(k)] = ((k.MalzemeAdi ?? "") + " " + (k.Aciklama ?? "")).Trim();
            // Belgeye sonradan eklenen, planda hiç olmayan satırlar da farktır.
            foreach (var r in BolunmusSiparisSatirlari().Where(r => belgeler.Contains(r["BelgeNo"].ToString().Trim())))
            {
                string anahtar = BolunmusAnahtar(r["BelgeNo"].ToString(), r["Malzeme"].ToString(), r["SecenekAciklamasi"].ToString());
                if (!adlar.ContainsKey(anahtar))
                    adlar[anahtar] = (r["MalzemeAdi"].ToString().Trim() + " " + r["SecenekAciklamasi"].ToString().Trim()).Trim();
            }

            var bekleyen = plan.Sevkiyatlar.Where(s => s.Durum == BolunmusSevkiyatData.SevkiyatBekliyor)
                .SelectMany(s => s.Kalemler)
                .GroupBy(BolunmusKalemAnahtari)
                .ToDictionary(g => g.Key, g => g.Sum(k => k.PlanAdet));

            var farklar = new List<string>();
            foreach (var cift in adlar)
            {
                int planAdet, bakiye;
                bekleyen.TryGetValue(cift.Key, out planAdet);
                erpBakiyeleri.TryGetValue(cift.Key, out bakiye);
                if (planAdet == bakiye) continue;

                string belge = belgeler.Count > 1 ? $" (belge {cift.Key.Split('\u001f')[0]})" : "";
                farklar.Add($"{cift.Value}: plan {planAdet}, ERP bakiye {bakiye}{belge}");
            }
            if (farklar.Count > 0) bolunmusFarklar[plan.Id] = farklar;
        }

        private void tvBolunmusPlanlar_NodeMouseClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            var plan = e.Node.Tag as BolunmusPlan;
            List<string> farklar;
            if (e.Button != MouseButtons.Left || plan == null || !bolunmusFarklar.TryGetValue(plan.Id, out farklar)) return;
            // Aç/kapat okuna tıklamak liste açmaz.
            if (tvBolunmusPlanlar.HitTest(e.Location).Location != TreeViewHitTestLocations.Label) return;

            const int sinir = 30;
            string metin = string.Join("\n", farklar.Take(sinir));
            if (farklar.Count > sinir) metin += $"\n... ve {farklar.Count - sinir} kalem daha";
            tvBolunmusPlanlar.SelectedNode = e.Node;
            MessageBox.Show(metin, "⚠ Plan ile ERP farkı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        #endregion

        #region 📚 ARŞİV PENCERESİ (SALT OKUNUR)

        private void btnBolunmusArsiv_Click(object sender, EventArgs e)
        {
            try
            {
                var planlar = BolunmusSevkiyatData.ArsivPlanlariGetir();
                if (planlar.Count == 0)
                {
                    MessageBox.Show("Arşivlenmiş plan yok.", "Bölünmüş Sevkiyat", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                using (var pencere = BolunmusArsivPenceresi(planlar))
                    pencere.ShowDialog(this);
            }
            catch (Exception ex) { BolunmusHataGoster("Arşiv açılamadı", ex); }
        }

        private static Form BolunmusArsivPenceresi(List<BolunmusPlan> planlar)
        {
            var form = new Form { Text = "Bölünmüş Sevkiyat Arşivi", ClientSize = new Size(1100, 620), StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, MinimizeBox = false };
            var bolme = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
            var ust = BolunmusSaltOkunurGrid("gridArsivPlan", "Müşteri", "Belgeler", "Oluşturma", "Sevkiyat", "Gönderilen Adet");
            var alt = BolunmusSaltOkunurGrid("gridArsivKalem", "Sevk", "Durum", "Plan Tarihi", "Gönderim", "Belge No", "Malzeme Kodu", "Malzeme Adı", "Renk", "Plan", "Gönderilen");
            bolme.Panel1.Controls.Add(ust);
            bolme.Panel2.Controls.Add(alt);
            form.Controls.Add(bolme);
            bolme.SplitterDistance = 220;

            foreach (var p in planlar)
            {
                int i = ust.Rows.Add(p.MusteriAdi, p.BelgeNolar, BolunmusTarih(p.OlusturmaTarihi), p.Sevkiyatlar.Count,
                    p.Sevkiyatlar.SelectMany(s => s.Kalemler).Sum(k => k.GonderilenAdet));
                ust.Rows[i].Tag = p;
            }

            Action kalemleriGoster = () =>
            {
                alt.Rows.Clear();
                var plan = ust.CurrentRow?.Tag as BolunmusPlan;
                if (plan == null) return;
                foreach (var s in plan.Sevkiyatlar)
                    foreach (var k in s.Kalemler)
                        alt.Rows.Add(s.SiraNo, s.Durum == BolunmusSevkiyatData.SevkiyatGonderildi ? "Gönderildi" : "Bekliyor",
                            s.PlanTarihi.HasValue ? BolunmusTarih(s.PlanTarihi.Value) : "",
                            s.GonderimTarihi.HasValue ? BolunmusTarih(s.GonderimTarihi.Value) : "",
                            k.BelgeNo, k.MalzemeKodu, k.MalzemeAdi, k.Aciklama, k.PlanAdet, k.GonderilenAdet);
            };
            ust.SelectionChanged += (s, e) => kalemleriGoster();
            form.Load += (s, e) => kalemleriGoster();

            Tema.Uygula(form);
            return form;
        }

        private static DataGridView BolunmusSaltOkunurGrid(string ad, params string[] basliklar)
        {
            var grid = new DataGridView
            {
                Name = ad,
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
            };
            foreach (string baslik in basliklar) grid.Columns.Add(baslik, baslik);
            return grid;
        }

        #endregion
    }
}
