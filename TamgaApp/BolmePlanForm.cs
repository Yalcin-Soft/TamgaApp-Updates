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
    /// Sipariş kalemlerini sevkiyatlara bölen pencere (kodla kurulur, tasarımcı dosyası yoktur).
    /// plan.Id = 0 ise yeni plan kaydeder, aksi halde mevcut planı günceller.
    /// Başarılı kayıtta DialogResult.OK döner.
    /// </summary>
    public class BolmePlanForm : Form
    {
        #region 🧱 ALANLAR VE MODELLER

        private const int SevkGenisligi = 140;

        private static readonly Color YesilRenk = Color.FromArgb(187, 247, 208);
        private static readonly Color SariRenk = Color.FromArgb(254, 240, 138);
        private static readonly Color KirmiziRenk = Color.FromArgb(254, 202, 202);
        private static readonly Color TuruncuRenk = Color.FromArgb(253, 186, 116);
        private static readonly Color GriRenk = Color.FromArgb(226, 232, 240);

        /// <summary>Grid satırı: aynı belge + malzeme + renk tek satırda toplanır.</summary>
        private class KalemSatiri
        {
            public string BelgeNo, MalzemeKodu, MalzemeAdi, Aciklama;
            public int Bakiye;
            public bool ListedeYok; // güncel sipariş listesinde bulunamayan plan kalemi
        }

        private class SevkSutunu
        {
            public BolunmusSevkiyat Sevkiyat;
            public bool Gonderildi;
            public DataGridViewTextBoxColumn Sutun;
            public Panel Kutu;
            public DateTimePicker Tarih;
            public TextBox Not;
        }

        private readonly BolunmusPlan plan;
        private readonly List<KalemSatiri> satirlar;
        private readonly List<SevkSutunu> sevkler = new List<SevkSutunu>();

        private DataGridView grid;
        private Panel baslikAlani, baslikKirpma;
        private Label lblTarih, lblNot;
        private ListBox lstUyarilar;
        private Button btnKalaniAktar;
        private bool degisti;

        #endregion

        #region 🏗️ KURULUM

        public BolmePlanForm(BolunmusPlan plan, DataTable siparisler)
        {
            this.plan = plan ?? throw new ArgumentNullException(nameof(plan));
            satirlar = SatirlariHazirla(plan, siparisler);

            ArayuzuKur();

            if (plan.Sevkiyatlar.Count == 0)
            {
                SevkiyatSutunuEkle(new BolunmusSevkiyat { PlanTarihi = DateTime.Today });
                SevkiyatSutunuEkle(new BolunmusSevkiyat { PlanTarihi = DateTime.Today });
            }
            else
            {
                foreach (var sevkiyat in plan.Sevkiyatlar) SevkiyatSutunuEkle(sevkiyat);
            }

            Hesapla();
            Tema.Uygula(this);
            degisti = false;
        }

        private void ArayuzuKur()
        {
            Text = plan.Id == 0 ? "Bölme Planı - Yeni" : "Bölme Planı - Düzenle";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(1120, 640);
            MinimumSize = new Size(900, 480);
            ShowInTaskbar = false;
            MinimizeBox = false;

            // Üst bilgi
            var ust = new Panel { Dock = DockStyle.Top, Height = 58 };
            ust.Controls.Add(new Label { Text = plan.MusteriAdi, AutoSize = false, Bounds = new Rectangle(12, 6, 1090, 26), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, Font = Tema.Yazi(13f, true), AutoEllipsis = true, UseMnemonic = false });
            ust.Controls.Add(new Label { Text = "Belgeler: " + plan.BelgeNolar, AutoSize = false, Bounds = new Rectangle(12, 33, 1090, 20), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, Font = Tema.Yazi(9.5f), AutoEllipsis = true, UseMnemonic = false });

            // Sevkiyat sütunlarının üstündeki tarih ve not alanları
            baslikAlani = new Panel { Dock = DockStyle.Top, Height = 62 };
            lblTarih = new Label { Text = "Plan tarihi", AutoSize = false, Size = new Size(90, 22), TextAlign = ContentAlignment.MiddleRight, Font = Tema.Yazi(9f, true) };
            lblNot = new Label { Text = "Not", AutoSize = false, Size = new Size(90, 22), TextAlign = ContentAlignment.MiddleRight, Font = Tema.Yazi(9f, true) };
            baslikKirpma = new Panel();
            baslikAlani.Controls.Add(lblTarih);
            baslikAlani.Controls.Add(lblNot);
            baslikAlani.Controls.Add(baslikKirpma);

            GridiKur();

            lstUyarilar = new ListBox { Dock = DockStyle.Bottom, Height = 72, IntegralHeight = false, Visible = false, HorizontalScrollbar = true, SelectionMode = SelectionMode.None };

            // Alt butonlar
            var alt = new Panel { Dock = DockStyle.Bottom, Height = 54 };
            var sol = new FlowLayoutPanel { Dock = DockStyle.Left, Width = 560, WrapContents = false, Padding = new Padding(8, 8, 0, 0) };
            sol.Controls.Add(Buton("+ Sevkiyat Ekle", 160, SystemColors.Control, (s, e) => SevkiyatEkle()));
            sol.Controls.Add(Buton("− Son Sevkiyatı Sil", 180, SystemColors.Control, (s, e) => SonSevkiyatiSil()));
            btnKalaniAktar = Buton("Kalanı Aktar", 150, SystemColors.Control, (s, e) => KalaniAktarMenusu());
            sol.Controls.Add(btnKalaniAktar);

            var sag = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 260, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 8, 8, 0) };
            var iptal = Buton("İptal", 110, SystemColors.Control, null);
            iptal.DialogResult = DialogResult.Cancel;
            sag.Controls.Add(iptal);
            sag.Controls.Add(Buton("Tamam", 130, Tema.Vurgu, (s, e) => Kaydet()));
            alt.Controls.Add(sol);
            alt.Controls.Add(sag);
            CancelButton = iptal;

            // Dock sırası: en son eklenen en dışa yerleşir.
            Controls.Add(grid);
            Controls.Add(baslikAlani);
            Controls.Add(ust);
            Controls.Add(lstUyarilar);
            Controls.Add(alt);

            FormClosing += (s, e) =>
            {
                if (DialogResult == DialogResult.OK || !degisti) return;
                if (MessageBox.Show("Yaptığınız değişiklikler kaydedilmedi. Pencere kapatılsın mı?", "Bölme Planı",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    e.Cancel = true;
            };
        }

        private static Button Buton(string metin, int genislik, Color renk, EventHandler tiklama)
        {
            var b = new Button { Text = metin, Size = new Size(genislik, 38), BackColor = renk, Font = Tema.Yazi(9.5f, true) };
            if (tiklama != null) b.Click += tiklama;
            return b;
        }

        private void GridiKur()
        {
            grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                AllowUserToResizeColumns = false,
                AllowUserToOrderColumns = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.CellSelect,
                MultiSelect = false
            };

            grid.Columns.Add(BilgiSutunu("BelgeNo", "Belge No", 90));
            grid.Columns.Add(BilgiSutunu("MalzemeKodu", "Malzeme Kodu", 110));
            grid.Columns.Add(BilgiSutunu("MalzemeAdi", "Malzeme Adı", 240));
            grid.Columns.Add(BilgiSutunu("Renk", "Renk", 110));
            grid.Columns.Add(BilgiSutunu("Bakiye", "Bakiye", 70));
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Kalan", HeaderText = "Kalan", Width = 80, ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable });

            foreach (var s in satirlar)
            {
                int i = grid.Rows.Add(s.BelgeNo, s.MalzemeKodu, s.MalzemeAdi, s.Aciklama, s.Bakiye, null);
                if (s.ListedeYok)
                    foreach (DataGridViewCell hucre in grid.Rows[i].Cells)
                        hucre.ToolTipText = "Güncel sipariş listesinde yok; bakiye plandaki toplam olarak alındı.";
            }

            grid.CellValueChanged += (s, e) =>
            {
                if (e.RowIndex < 0 || !sevkler.Any(x => x.Sutun.Index == e.ColumnIndex)) return;
                degisti = true;
                Hesapla();
            };
            grid.CellEndEdit += (s, e) =>
            {
                var hucre = grid.Rows[e.RowIndex].Cells[e.ColumnIndex];
                int adet = Adet(hucre.Value);
                hucre.Value = adet > 0 ? (object)adet : null;
            };
            grid.EditingControlShowing += (s, e) =>
            {
                var kutu = e.Control as TextBox;
                if (kutu == null) return;
                kutu.KeyPress -= SadeceRakam;
                kutu.KeyPress += SadeceRakam;
            };
            grid.Scroll += (s, e) => BasliklariHizala();
            grid.SizeChanged += (s, e) => BasliklariHizala();
        }

        private static DataGridViewTextBoxColumn BilgiSutunu(string ad, string baslik, int genislik)
        {
            return new DataGridViewTextBoxColumn { Name = ad, HeaderText = baslik, Width = genislik, ReadOnly = true, Frozen = true, SortMode = DataGridViewColumnSortMode.NotSortable };
        }

        private static void SadeceRakam(object sender, KeyPressEventArgs e)
        {
            if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true;
        }

        #endregion

        #region 📋 SATIRLARI HAZIRLAMA

        private static string Anahtar(string belge, string kod, string aciklama)
        {
            return (belge ?? "").Trim() + "\u001f" + (kod ?? "").Trim() + "\u001f" + (aciklama ?? "").Trim();
        }

        private static List<KalemSatiri> SatirlariHazirla(BolunmusPlan plan, DataTable siparisler)
        {
            var belgeler = new HashSet<string>((plan.BelgeNolar ?? "").Split(',').Select(b => b.Trim()).Where(b => b.Length > 0));
            var sozluk = new Dictionary<string, KalemSatiri>();
            var bakiyeler = new Dictionary<string, decimal>();
            var sonuc = new List<KalemSatiri>();

            if (siparisler != null && siparisler.Columns.Contains("BelgeNo"))
            {
                foreach (DataRow r in siparisler.Rows)
                {
                    string belge = r["BelgeNo"].ToString().Trim();
                    if (!belgeler.Contains(belge)) continue;

                    string kod = r["Malzeme"].ToString().Trim();
                    string aciklama = r["SecenekAciklamasi"].ToString().Trim();
                    string anahtar = Anahtar(belge, kod, aciklama);
                    if (!sozluk.ContainsKey(anahtar))
                    {
                        var satir = new KalemSatiri { BelgeNo = belge, MalzemeKodu = kod, MalzemeAdi = r["MalzemeAdi"].ToString().Trim(), Aciklama = aciklama };
                        sozluk.Add(anahtar, satir);
                        bakiyeler.Add(anahtar, 0);
                        sonuc.Add(satir);
                    }
                    if (r["Bakiye"] != DBNull.Value) bakiyeler[anahtar] += Convert.ToDecimal(r["Bakiye"]);
                }
            }
            foreach (var cift in sozluk) cift.Value.Bakiye = Convert.ToInt32(bakiyeler[cift.Key]);

            // Planda olup güncel listede olmayan kalemler kaybolmasın.
            foreach (var cift in plan.Sevkiyatlar.SelectMany(s => s.Kalemler.Select(k => new { s.Durum, Kalem = k })))
            {
                var k = cift.Kalem;
                string anahtar = Anahtar(k.BelgeNo, k.MalzemeKodu, k.Aciklama);
                KalemSatiri satir;
                if (!sozluk.TryGetValue(anahtar, out satir))
                {
                    satir = new KalemSatiri { BelgeNo = (k.BelgeNo ?? "").Trim(), MalzemeKodu = (k.MalzemeKodu ?? "").Trim(), MalzemeAdi = k.MalzemeAdi, Aciklama = (k.Aciklama ?? "").Trim(), ListedeYok = true };
                    sozluk.Add(anahtar, satir);
                    sonuc.Add(satir);
                }
                if (satir.ListedeYok && cift.Durum != BolunmusSevkiyatData.SevkiyatGonderildi) satir.Bakiye += k.PlanAdet;
            }
            return sonuc;
        }

        #endregion

        #region 🚚 SEVKİYAT SÜTUNLARI

        private void SevkiyatSutunuEkle(BolunmusSevkiyat sevkiyat)
        {
            var s = new SevkSutunu { Sevkiyat = sevkiyat, Gonderildi = sevkiyat.Durum == BolunmusSevkiyatData.SevkiyatGonderildi };
            int sira = sevkler.Count + 1;

            s.Sutun = new DataGridViewTextBoxColumn
            {
                Name = "Sevk" + sira,
                HeaderText = sira + ". Sevk" + (s.Gonderildi ? " ✓" : ""),
                Width = SevkGenisligi,
                MaxInputLength = 6,
                ReadOnly = s.Gonderildi,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                ToolTipText = s.Gonderildi ? "Gönderildi (salt okunur)" : ""
            };
            if (s.Gonderildi) s.Sutun.DefaultCellStyle.BackColor = GriRenk;
            grid.Columns.Insert(grid.Columns["Kalan"].Index, s.Sutun);

            for (int i = 0; i < satirlar.Count; i++)
            {
                var satir = satirlar[i];
                string anahtar = Anahtar(satir.BelgeNo, satir.MalzemeKodu, satir.Aciklama);
                int adet = sevkiyat.Kalemler.Where(k => Anahtar(k.BelgeNo, k.MalzemeKodu, k.Aciklama) == anahtar).Sum(k => k.PlanAdet);
                grid.Rows[i].Cells[s.Sutun.Index].Value = adet > 0 ? (object)adet : null;
            }

            s.Kutu = new Panel { Size = new Size(SevkGenisligi, 62) };
            s.Tarih = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "dd.MM.yyyy", Bounds = new Rectangle(3, 4, SevkGenisligi - 6, 24), Value = sevkiyat.PlanTarihi ?? DateTime.Today, Enabled = !s.Gonderildi };
            s.Not = new TextBox { Bounds = new Rectangle(3, 33, SevkGenisligi - 6, 24), Text = sevkiyat.Notlar ?? "", Enabled = !s.Gonderildi };
            s.Tarih.ValueChanged += (o, e) => degisti = true;
            s.Not.TextChanged += (o, e) => degisti = true;
            s.Kutu.Controls.Add(s.Tarih);
            s.Kutu.Controls.Add(s.Not);
            baslikKirpma.Controls.Add(s.Kutu);

            sevkler.Add(s);
            BasliklariHizala();
        }

        /// <summary>Tarih/not kutularını grid sütunlarıyla aynı hizaya getirir (yatay kaydırma dahil).</summary>
        private void BasliklariHizala()
        {
            if (baslikKirpma == null) return;
            int sabit = grid.Columns.Cast<DataGridViewColumn>().Where(c => c.Frozen).Sum(c => c.Width) + 1;
            lblTarih.Location = new Point(sabit - lblTarih.Width - 4, 4);
            lblNot.Location = new Point(sabit - lblNot.Width - 4, 33);
            baslikKirpma.Bounds = new Rectangle(sabit, 0, Math.Max(0, grid.Width - sabit), 62);
            for (int i = 0; i < sevkler.Count; i++)
                sevkler[i].Kutu.Left = i * SevkGenisligi - grid.HorizontalScrollingOffset;
        }

        private void SevkiyatEkle()
        {
            grid.EndEdit();
            SevkiyatSutunuEkle(new BolunmusSevkiyat { PlanTarihi = sevkler.Count > 0 ? sevkler.Last().Tarih.Value.Date : DateTime.Today });
            Tema.Uygula(baslikKirpma);
            degisti = true;
            Hesapla();
        }

        private void SonSevkiyatiSil()
        {
            grid.EndEdit();
            if (sevkler.Count <= 1) return;
            var son = sevkler.Last();

            if (son.Gonderildi)
            {
                MessageBox.Show("Son sevkiyat gönderilmiş, silinemez.", "Bölme Planı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            bool dolu = grid.Rows.Cast<DataGridViewRow>().Any(r => Adet(r.Cells[son.Sutun.Index].Value) > 0);
            if (dolu && MessageBox.Show(sevkler.Count + ". sevkiyatta girilmiş adetler var. Silinsin mi?", "Bölme Planı",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            sevkler.Remove(son);
            grid.Columns.Remove(son.Sutun);
            baslikKirpma.Controls.Remove(son.Kutu);
            son.Kutu.Dispose();
            degisti = true;
            BasliklariHizala();
            Hesapla();
        }

        private void KalaniAktarMenusu()
        {
            grid.EndEdit();
            var menu = new ContextMenuStrip();
            for (int i = 0; i < sevkler.Count; i++)
            {
                if (sevkler[i].Gonderildi) continue;
                int sira = i;
                menu.Items.Add((i + 1) + ". Sevk", null, (s, e) => KalaniAktar(sira));
            }
            if (menu.Items.Count == 0) menu.Items.Add("Aktarılabilecek sevkiyat yok").Enabled = false;
            menu.Show(btnKalaniAktar, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        }

        /// <summary>Tüm satırlardaki pozitif kalanı seçilen sevkiyata ekler.</summary>
        internal void KalaniAktar(int sevkSirasi)
        {
            var s = sevkler[sevkSirasi];
            if (s.Gonderildi) return;
            for (int i = 0; i < satirlar.Count; i++)
            {
                int kalan = Kalan(i);
                if (kalan <= 0) continue;
                var hucre = grid.Rows[i].Cells[s.Sutun.Index];
                hucre.Value = Adet(hucre.Value) + kalan;
            }
        }

        #endregion

        #region 🧮 KALAN VE TAKIM UYARISI

        private static int Adet(object deger)
        {
            int adet;
            return int.TryParse(Convert.ToString(deger), out adet) && adet > 0 ? adet : 0;
        }

        // ERP bakiyesi sevk edilenleri zaten düşer; bu yüzden yalnızca bekleyen sevkiyatlar çıkarılır.
        private int Kalan(int satir)
        {
            return satirlar[satir].Bakiye - sevkler.Where(s => !s.Gonderildi).Sum(s => Adet(grid.Rows[satir].Cells[s.Sutun.Index].Value));
        }

        private void Hesapla()
        {
            // Önce temel renkler
            for (int i = 0; i < satirlar.Count; i++)
            {
                var hucreler = grid.Rows[i].Cells;
                foreach (DataGridViewCell hucre in hucreler) hucre.Style.BackColor = Color.Empty;
                if (satirlar[i].ListedeYok) hucreler["Bakiye"].Style.BackColor = GriRenk;

                int kalan = Kalan(i);
                hucreler["Kalan"].Value = kalan;
                hucreler["Kalan"].Style.BackColor = kalan == 0 ? YesilRenk : kalan > 0 ? SariRenk : KirmiziRenk;
            }

            // Sonra takım uyarıları (turuncu); Kalan sütununun rengi korunur.
            var uyarilar = new List<string>();
            var takimlar = Enumerable.Range(0, satirlar.Count)
                .Select(i => new { Satir = i, Takim = TakimCoz(satirlar[i].MalzemeAdi) })
                .Where(x => x.Takim != null)
                .GroupBy(x => x.Takim.Item1)
                .ToList();

            for (int j = 0; j < sevkler.Count; j++)
            {
                int sutun = sevkler[j].Sutun.Index;
                foreach (var takim in takimlar)
                {
                    int alt = takim.Where(x => !x.Takim.Item3).Sum(x => Adet(grid.Rows[x.Satir].Cells[sutun].Value));
                    int ust = takim.Where(x => x.Takim.Item3).Sum(x => Adet(grid.Rows[x.Satir].Cells[sutun].Value));
                    if (alt == ust) continue;

                    uyarilar.Add($"⚠ {j + 1}. Sevk - {takim.First().Takim.Item2}: Alt {alt}, Üst {ust}");
                    foreach (var x in takim)
                        foreach (DataGridViewCell hucre in grid.Rows[x.Satir].Cells)
                            if (hucre.OwningColumn.Name != "Kalan") hucre.Style.BackColor = TuruncuRenk;
                }
            }

            int eksik = satirlar.Count(s => s.ListedeYok);
            if (eksik > 0) uyarilar.Add($"ℹ {eksik} kalem güncel sipariş listesinde yok; bakiyeleri plandaki toplam olarak alındı.");

            lstUyarilar.BeginUpdate();
            lstUyarilar.Items.Clear();
            lstUyarilar.Items.AddRange(uyarilar.ToArray());
            lstUyarilar.EndUpdate();
            lstUyarilar.Visible = uyarilar.Count > 0;
        }

        /// <summary>
        /// Adında "Alt" veya "Üst" kelimesi geçen ürünü çözer: (eşleştirme anahtarı, görünen ad, üst mü).
        /// Anahtar, bu kelimeler çıkarıldıktan sonra kalan ad ve ebattır. Takım parçası değilse null.
        /// </summary>
        internal static Tuple<string, string, bool> TakimCoz(string malzemeAdi)
        {
            var tr = new CultureInfo("tr-TR");
            bool altVar = false, ustVar = false;
            var kalanlar = new List<string>();

            foreach (string kelime in (malzemeAdi ?? "").Split(new[] { ' ', '\t', '-', '_', '/', '(', ')', ',', '+' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string kucuk = kelime.ToLower(tr).Trim('.');
                if (kucuk == "alt") altVar = true;
                else if (kucuk == "üst" || kucuk == "ust") ustVar = true;
                else kalanlar.Add(kelime);
            }
            if (altVar == ustVar) return null; // ikisi de yok ya da ikisi birden (takım hâlinde ürün)

            string ad = string.Join(" ", kalanlar);
            return Tuple.Create(ad.ToLower(tr).Replace('ı', 'i'), ad, ustVar);
        }

        #endregion

        #region 💾 KAYDETME

        /// <summary>
        /// Ekrandaki duruma göre plan nesnesini hazırlar. Boş sütunlar atlanır;
        /// gönderilmiş sevkiyatların içeriğine dokunulmaz.
        /// </summary>
        internal BolunmusPlan PlaniOlustur()
        {
            var sevkiyatlar = new List<BolunmusSevkiyat>();

            foreach (var s in sevkler)
            {
                var sevkiyat = s.Sevkiyat;
                if (!s.Gonderildi)
                {
                    var kalemler = new List<BolunmusKalem>();
                    for (int i = 0; i < satirlar.Count; i++)
                    {
                        var satir = satirlar[i];
                        string anahtar = Anahtar(satir.BelgeNo, satir.MalzemeKodu, satir.Aciklama);
                        var eskiler = sevkiyat.Kalemler.Where(k => Anahtar(k.BelgeNo, k.MalzemeKodu, k.Aciklama) == anahtar).ToList();
                        int adet = Adet(grid.Rows[i].Cells[s.Sutun.Index].Value);
                        int gonderilen = eskiler.Sum(k => k.GonderilenAdet);
                        if (adet == 0 && gonderilen == 0) continue;

                        // Mevcut kalem varsa Id'si korunur.
                        kalemler.Add(new BolunmusKalem
                        {
                            Id = eskiler.Count > 0 ? eskiler[0].Id : 0,
                            BelgeNo = satir.BelgeNo,
                            MalzemeKodu = satir.MalzemeKodu,
                            MalzemeAdi = satir.MalzemeAdi,
                            Aciklama = satir.Aciklama,
                            PlanAdet = adet,
                            GonderilenAdet = gonderilen
                        });
                    }
                    if (kalemler.Count == 0) continue;

                    sevkiyat = new BolunmusSevkiyat
                    {
                        Id = s.Sevkiyat.Id,
                        PlanTarihi = s.Tarih.Value.Date,
                        Notlar = s.Not.Text.Trim(),
                        Durum = s.Sevkiyat.Durum,
                        GonderimTarihi = s.Sevkiyat.GonderimTarihi,
                        Kalemler = kalemler
                    };
                }
                sevkiyat.SiraNo = sevkiyatlar.Count + 1;
                sevkiyatlar.Add(sevkiyat);
            }

            return new BolunmusPlan
            {
                Id = plan.Id,
                MusteriAdi = plan.MusteriAdi,
                SevkMusteri = plan.SevkMusteri,
                BelgeNolar = plan.BelgeNolar,
                OlusturmaTarihi = plan.OlusturmaTarihi,
                Durum = plan.Durum,
                Notlar = plan.Notlar,
                Sevkiyatlar = sevkiyatlar
            };
        }

        private void Kaydet()
        {
            try
            {
                grid.EndEdit();
                var kalanlar = Enumerable.Range(0, satirlar.Count).Select(Kalan).ToList();

                if (kalanlar.Any(k => k < 0))
                {
                    MessageBox.Show("Bakiyeden fazla planlanan ürün var (Kalan sütunu kırmızı). Düzeltmeden kaydedilemez.", "Kaydedilemedi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                var yeni = PlaniOlustur();
                if (yeni.Sevkiyatlar.Count == 0)
                {
                    MessageBox.Show("En az bir sevkiyata adet girin.", "Kaydedilemedi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (kalanlar.Any(k => k > 0) &&
                    MessageBox.Show("Planlanmamış ürün var, yine de kaydedilsin mi?", "Bölme Planı", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;

                if (yeni.Id == 0)
                {
                    var bolunmusler = BolunmusSevkiyatData.AktifPlandakiBelgeler();
                    var cakisan = yeni.BelgeNolar.Split(',').Select(b => b.Trim()).Where(bolunmusler.Contains).ToList();
                    if (cakisan.Count > 0)
                    {
                        MessageBox.Show("Şu belgeler zaten aktif bir planda: " + string.Join(", ", cakisan), "Kaydedilemedi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    BolunmusSevkiyatData.PlanKaydet(yeni);
                    Gunluk.Yaz("Sevkiyat", "Bölünmüş sevkiyat planı oluşturuldu", yeni.MusteriAdi + " | " + yeni.BelgeNolar);
                }
                else
                {
                    BolunmusSevkiyatData.PlanGuncelle(yeni);
                    Gunluk.Yaz("Sevkiyat", "Bölünmüş sevkiyat planı güncellendi", yeni.MusteriAdi + " | " + yeni.BelgeNolar);
                }

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Plan kaydedilemedi:\n" + ex.Message, "Hata", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        #endregion
    }
}
