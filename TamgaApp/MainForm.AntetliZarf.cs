#region 1 - Kullanımlar
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
#endregion

namespace TamgaApp
{
    public partial class MainForm
    {
        #region 2 - ✉️ 32. ANTETLİ DL ZARF: Tasarım ayarları (konumları buradan değiştirin)

        // DL zarf, yatay: 220 x 110 mm. Tüm ölçüler milimetre; sol-üst köşe (0,0).
        private static class AntetTasarim
        {
            public const float SayfaGenislikMm = 220f;
            public const float SayfaYukseklikMm = 110f;

            // Logo: sol üst (eski baskılı zarftaki logo yeri)
            public const float LogoSolMm = 12f;
            public const float LogoUstMm = 8f;
            public const float LogoGenislikMm = 58f;          // Yükseklik orantılı (~14 mm)

            // Web adresi: sağ üst (eski baskılı zarftaki yeri)
            public const float WebSagMm = 12f;
            public const float WebUstMm = 12f;

            // Gönderici adresi: sol alt (sarıyla işaretlenen alan)
            public const float AdresSolMm = 12f;
            public const float AdresUstMm = 74f;
            public const float AdresGenislikMm = 88f;         // Alıcı bloğuyla yan yana çakışmasın

            // Alıcı adresi: sağ orta, geniş ve belirgin
            public const float AliciSolMm = 102f;
            public const float AliciUstMm = 34f;
            public const float AliciGenislikMm = 108f;
            public const float AliciFirmaPt = 13f;
            public const float AliciAdresPt = 11f;
            public const float AliciIlPt = 12f;
            public const float AliciTelefonPt = 10f;

            public const string Renk = "#113855";             // Logodaki lacivert

            public const string FirmaUnvani = "İsvea Seramik ve Banyo Ürünleri Sanayi A.Ş";
            public static readonly string[] AdresSatirlari =
            {
                "Pınarçay OSB Mevkii Organize San.Böl. 6. Cadde No:1-7/2",
                "MERKEZ / ÇORUM",
                "Tel: 0364 254 92 06   Fax: 0364 254 92 09",
                "Web Sitesi: www.isveabagno.it",
                "E-Posta: e-fatura@isveabagno.it"
            };
            public const string WebAdresi = "www.isveabagno.it";

            public const string LogoDosyasi = @"Resimler\isvea_logo.png";
        }

        #endregion

        #region 3 - Onay kutusu (Normal Zarf Yazdırma sağ paneli)

        private CheckBox chkAntetliDlZarf;

        private static string AntetliZarfAyarDosyasi =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TamgaApp", "AntetliZarf.txt");

        /// <summary>NormalZarfPaneliniDuzenle() başında çağrılır; kutu "Seçilenleri Temizle" ile firma listesi arasına yerleşir.</summary>
        private void AntetliZarfSecenegiEkle()
        {
            if (panel1 == null || chkAntetliDlZarf != null) return;

            bool kayitli = false;
            try { kayitli = File.Exists(AntetliZarfAyarDosyasi) && File.ReadAllText(AntetliZarfAyarDosyasi).Trim() == "1"; } catch { }

            chkAntetliDlZarf = new CheckBox
            {
                Name = "chkAntetliDlZarf",
                Text = "İsvea antetli DL zarfa yazdır",
                AutoSize = false,
                Height = 30,
                Width = 180,
                Checked = kayitli,
                Cursor = Cursors.Hand,
                Font = Tema.Yazi(9.5f, true),
                // Panel, nesneleri Top değerine göre dizdiği için kutu firma listesinin hemen üstüne gelir
                Top = (lstSecilenFirmalar != null ? lstSecilenFirmalar.Top : 360) - 1,
                Left = 6
            };

            new ToolTip().SetToolTip(chkAntetliDlZarf,
                "İşaretliyse 'Seçilenleri Yazdır' boş DL zarfa (220x110 mm) İsvea logosu ve gönderici adresiyle birlikte basar.\n" +
                "Alıcı adresi geniş ve kalın olarak sağ ortaya basılır.");

            chkAntetliDlZarf.CheckedChanged += (s, e) =>
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(AntetliZarfAyarDosyasi));
                    File.WriteAllText(AntetliZarfAyarDosyasi, chkAntetliDlZarf.Checked ? "1" : "0");
                }
                catch { }
            };

            panel1.Controls.Add(chkAntetliDlZarf);
        }

        private bool AntetliDlZarfSecili => chkAntetliDlZarf != null && chkAntetliDlZarf.Checked;

        #endregion

        #region 4 - Antetli HTML üretimi

        private static string antetLogoBase64Onbellek;

        /// <summary>
        /// Her firma için bir DL sayfa üretir: logo + web + gönderici adresi + geniş ve belirgin alıcı bloğu.
        /// Antetli modda alıcı yerleşimi şablondan değil buradaki AntetTasarim ayarlarından gelir.
        /// </summary>
        private string AntetliDlZarfHtml(TemplateFile sablon, List<Firma> firmalar)
        {
            string logo = AntetLogoBase64();
            if (logo == null)
            {
                var c = MessageBox.Show("İsvea logosu bulunamadı:\n" + Path.Combine(AppDomain.CurrentDomain.BaseDirectory, AntetTasarim.LogoDosyasi) +
                    "\n\nLogosuz (yalnızca adresle) yazdırılsın mı?", "Logo Yok", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (c != DialogResult.Yes) return null;
            }

            Func<float, string> mm = d => d.ToString("0.##", CultureInfo.InvariantCulture) + "mm";
            var html = new StringBuilder();
            html.AppendLine("<!DOCTYPE html><html lang='tr'><head><meta charset='utf-8'><style>");
            html.AppendLine($"@page {{ size: {mm(AntetTasarim.SayfaGenislikMm)} {mm(AntetTasarim.SayfaYukseklikMm)}; margin: 0; }}");
            html.AppendLine("body { margin: 0; padding: 0; -webkit-print-color-adjust: exact; print-color-adjust: exact; }");
            html.AppendLine($".zarf {{ position: relative; width: {mm(AntetTasarim.SayfaGenislikMm)}; height: {mm(AntetTasarim.SayfaYukseklikMm)}; page-break-after: always; overflow: hidden; background: white; }}");
            html.AppendLine(".zarf:last-child { page-break-after: auto; }");
            html.Append(AntetCss());
            html.AppendLine("</style></head><body>");

            string govde = AntetGovdesi(logo);
            foreach (Firma f in firmalar)
            {
                html.Append("<div class='zarf'>").Append(govde).Append(AliciBlogu(f)).AppendLine("</div>");
            }

            html.AppendLine("</body></html>");
            return html.ToString();
        }

        private static string AliciBlogu(Firma f)
        {
            if (f == null) return "";
            var sb = new StringBuilder("<div class='alici'>");
            sb.Append("<div class='sayin'>Sayın</div>");
            sb.Append($"<div class='ad'>{Html(f.FirmaAdi)}</div>");
            if (!string.IsNullOrWhiteSpace(f.Adres)) sb.Append($"<div class='adres'>{Html(f.Adres).Replace("\n", "<br>")}</div>");
            if (!string.IsNullOrWhiteSpace(f.Il)) sb.Append($"<div class='il'>{Html(f.Il)}</div>");

            string tel = string.Join("   ", new[] { f.Telefon1, f.Telefon2 }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()));
            if (tel.Length > 0) sb.Append($"<div class='tel'>Tel: {Html(tel)}</div>");
            sb.Append("</div>");
            return sb.ToString();
        }

        private static string AntetCss()
        {
            Func<float, string> mm = d => d.ToString("0.##", CultureInfo.InvariantCulture) + "mm";
            var css = new StringBuilder();
            css.AppendLine($".antet-logo {{ position: absolute; left: {mm(AntetTasarim.LogoSolMm)}; top: {mm(AntetTasarim.LogoUstMm)}; width: {mm(AntetTasarim.LogoGenislikMm)}; height: auto; }}");
            css.AppendLine($".antet-web {{ position: absolute; right: {mm(AntetTasarim.WebSagMm)}; top: {mm(AntetTasarim.WebUstMm)}; font-family: 'Segoe UI', Arial, sans-serif; font-size: 8pt; color: {AntetTasarim.Renk}; letter-spacing: 0.2px; }}");
            css.AppendLine($".antet-adres {{ position: absolute; left: {mm(AntetTasarim.AdresSolMm)}; top: {mm(AntetTasarim.AdresUstMm)}; width: {mm(AntetTasarim.AdresGenislikMm)}; " +
                           $"font-family: 'Segoe UI', Arial, sans-serif; font-size: 8pt; line-height: 1.3; color: #111827; border-bottom: 0.3mm solid {AntetTasarim.Renk}; padding-bottom: 1.2mm; }}");
            css.AppendLine($".antet-adres .unvan {{ font-size: 9.5pt; font-weight: bold; color: {AntetTasarim.Renk}; }}");

            Func<float, string> pt = d => d.ToString("0.##", CultureInfo.InvariantCulture) + "pt";
            css.AppendLine($".alici {{ position: absolute; left: {mm(AntetTasarim.AliciSolMm)}; top: {mm(AntetTasarim.AliciUstMm)}; width: {mm(AntetTasarim.AliciGenislikMm)}; " +
                           "font-family: 'Segoe UI', Arial, sans-serif; color: #000; word-wrap: break-word; }");
            css.AppendLine(".alici .sayin { font-size: 9pt; color: #374151; margin-bottom: 0.8mm; }");
            css.AppendLine($".alici .ad {{ font-size: {pt(AntetTasarim.AliciFirmaPt)}; font-weight: 800; line-height: 1.15; }}");
            css.AppendLine($".alici .adres {{ font-size: {pt(AntetTasarim.AliciAdresPt)}; font-weight: 600; line-height: 1.25; margin-top: 1.6mm; }}");
            css.AppendLine($".alici .il {{ font-size: {pt(AntetTasarim.AliciIlPt)}; font-weight: 800; margin-top: 1mm; text-transform: uppercase; }}");
            css.AppendLine($".alici .tel {{ font-size: {pt(AntetTasarim.AliciTelefonPt)}; font-weight: 600; margin-top: 1mm; }}");
            return css.ToString();
        }

        private static string AntetGovdesi(string logoBase64)
        {
            var sb = new StringBuilder();
            if (logoBase64 != null) sb.Append($"<img class='antet-logo' src='data:image/png;base64,{logoBase64}' />");
            sb.Append($"<div class='antet-web'>{Html(AntetTasarim.WebAdresi)}</div>");
            sb.Append("<div class='antet-adres'>");
            sb.Append($"<div class='unvan'>{Html(AntetTasarim.FirmaUnvani)}</div>");
            foreach (string satir in AntetTasarim.AdresSatirlari) sb.Append($"<div>{Html(satir)}</div>");
            sb.Append("</div>");
            return sb.ToString();
        }

        private static string AntetLogoBase64()
        {
            if (antetLogoBase64Onbellek != null) return antetLogoBase64Onbellek;
            try
            {
                string yol = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, AntetTasarim.LogoDosyasi);
                if (!File.Exists(yol)) return null;
                antetLogoBase64Onbellek = Convert.ToBase64String(File.ReadAllBytes(yol));
                return antetLogoBase64Onbellek;
            }
            catch { return null; }
        }

        #endregion
    }
}
