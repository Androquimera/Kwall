// Kwall -- trocador de papel de parede leve.
//
// Prepara um BMP completo antes de pedir ao Windows a troca do wallpaper.
// A imagem anterior permanece aplicada durante a preparacao.
//
// Compila com o csc.exe do .NET Framework 4 que ja vem no Windows -- sem SDK,
// sem pacote, sem dependencia. Ver compilar.sh.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Kwall")]
[assembly: AssemblyProduct("Kwall")]
[assembly: AssemblyDescription("Trocador leve de papel de parede para Windows")]
[assembly: AssemblyVersion("1.3.1.0")]
[assembly: AssemblyFileVersion("1.3.1.0")]
[assembly: AssemblyInformationalVersion("1.3.1")]

namespace Kwall
{
    static class Nativo
    {
        public const uint SPI_SETDESKWALLPAPER = 0x0014;
        public const uint SPIF_UPDATEINIFILE = 0x01;
        public const uint SPIF_SENDCHANGE = 0x02;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SystemParametersInfoW(uint acao, uint parametro, string valor, uint flags);

        // A mesma comparacao que o Explorer usa: "9.jpg" vem antes de "10.jpg".
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        public static extern int StrCmpLogicalW(string a, string b);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr icone);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr janela);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int tecla);

        [DllImport("kernel32.dll")]
        public static extern bool AttachConsole(int processo);
    }

    sealed class OrdemNatural : IComparer<string>
    {
        public int Compare(string a, string b) { return Nativo.StrCmpLogicalW(a, b); }
    }

    // Ajuste da imagem na tela, nos valores que o proprio Windows entende.
    static class Ajuste
    {
        public const int Centralizar = 0;
        public const int Esticar = 2;
        public const int Ajustar = 6;    // cabe inteira, sem cortar
        public const int Preencher = 10; // enche a tela, corta a sobra
    }

    static class Enquadramento
    {
        public static Rectangle Preencher(Size imagem, Size tela, PointF? posicaoManual)
        {
            return Manual(imagem, tela,
                posicaoManual ?? new PointF(0.5f, 0.5f), 1f);
        }

        public static float ZoomMinimo(Size imagem, Size tela)
        {
            float preencher = Math.Max(
                tela.Width / (float)imagem.Width,
                tela.Height / (float)imagem.Height);
            float ajustar = Math.Min(
                tela.Width / (float)imagem.Width,
                tela.Height / (float)imagem.Height);
            return ajustar / preencher;
        }

        public static Rectangle Manual(Size imagem, Size tela, PointF posicao, float zoom)
        {
            float preencher = Math.Max(
                tela.Width / (float)imagem.Width,
                tela.Height / (float)imagem.Height);
            float minimo = ZoomMinimo(imagem, tela);
            zoom = Math.Max(minimo, Math.Min(4f, zoom));
            float escala = preencher * zoom;
            int largura = Math.Max(1, (int)Math.Ceiling(imagem.Width * escala));
            int altura = Math.Max(1, (int)Math.Ceiling(imagem.Height * escala));
            float x = Math.Max(0f, Math.Min(1f, posicao.X));
            float y = Math.Max(0f, Math.Min(1f, posicao.Y));
            return new Rectangle(
                (int)Math.Round((tela.Width - largura) * x),
                (int)Math.Round((tela.Height - altura) * y),
                largura, altura);
        }

        public static float AjustarZoom(Size imagem, Size tela, float atual, int delta)
        {
            if (delta == 0) return atual;
            float fator = delta > 0 ? 1.1f : (1f / 1.1f);
            return Math.Max(ZoomMinimo(imagem, tela), Math.Min(4f, atual * fator));
        }
    }

    static class Diagnostico
    {
        static readonly object trava = new object();

        public static string CaminhoLog()
        {
            string dir = Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData), "Kwall");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "kwall.log");
        }

        public static void Registrar(string origem, Exception erro)
        {
            try
            {
                lock (trava)
                {
                    string caminho = CaminhoLog();
                    if (File.Exists(caminho) && new FileInfo(caminho).Length > 1024 * 1024)
                        File.Delete(caminho);
                    File.AppendAllText(caminho,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + origem + "] " +
                        erro + Environment.NewLine + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    static class Inicializacao
    {
        public static string Comando(string executavel)
        {
            return "\"" + executavel + "\"";
        }

        public static bool Aceitou(DialogResult resposta)
        {
            return resposta == DialogResult.Yes;
        }

        public static void Definir(bool ativar)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (ativar)
                        k.SetValue("Kwall", Comando(Application.ExecutablePath),
                            RegistryValueKind.String);
                    else
                        k.DeleteValue("Kwall", false);
                    k.DeleteValue("KaelithWall", false);
                }
            }
            catch (Exception e) { Diagnostico.Registrar("inicializacao", e); }
        }
    }

    static class MenuDesktop
    {
        const string Chave = @"Software\Classes\DesktopBackground\Shell\Kwall";

        public static string Comando(string executavel)
        {
            return "\"" + executavel + "\" --menu";
        }

        public static void Registrar()
        {
            try
            {
                using (RegistryKey menu = Registry.CurrentUser.CreateSubKey(Chave))
                {
                    menu.SetValue("MUIVerb", "Kwall", RegistryValueKind.String);
                    menu.SetValue("Icon", Application.ExecutablePath,
                        RegistryValueKind.String);
                    menu.SetValue("Position", "Top", RegistryValueKind.String);
                    using (RegistryKey comando = menu.CreateSubKey("command"))
                        comando.SetValue(null, Comando(Application.ExecutablePath),
                            RegistryValueKind.String);
                }
                Registry.CurrentUser.DeleteSubKeyTree(
                    @"Software\Classes\DesktopBackground\Shell\KaelithWall", false);
            }
            catch (Exception e) { Diagnostico.Registrar("menu-desktop", e); }
        }
    }

    static class ControleRemoto
    {
        public const string EventoMenu = @"Local\Kwall_abrir_menu";

        public static bool PedirMenu()
        {
            try
            {
                using (EventWaitHandle evento = EventWaitHandle.OpenExisting(EventoMenu))
                {
                    evento.Set();
                    return true;
                }
            }
            catch (WaitHandleCannotBeOpenedException) { return false; }
            catch (Exception e)
            {
                Diagnostico.Registrar("controle-remoto", e);
                return false;
            }
        }
    }

    sealed class Config
    {
        public string Pasta = "";
        public int Intervalo = 10;        // segundos
        public bool Aleatorio = true;
        public bool Pausado = false;
        public bool Subpastas = false;
        public int Ajuste = Kwall.Ajuste.Preencher;
        public string Atual = "";
        public bool MemoriaExibicao = false;
        public int VersaoRandomizacao = 0;
        public bool PosicoesIdentificadas = false;
        public bool InicioWindowsDefinido = false;
        public bool IniciarWindows = false;
        public readonly List<string> PastasRecentes = new List<string>();
        public readonly List<string> OrdemAleatoria = new List<string>();
        public readonly List<string> ExibidasNaRodada = new List<string>();
        public readonly List<string> HistoricoRecente = new List<string>();
        public readonly List<string> RodadaAnterior = new List<string>();
        readonly Dictionary<string, PointF> posicoes =
            new Dictionary<string, PointF>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, PointF> posicoesPorId =
            new Dictionary<string, PointF>(StringComparer.Ordinal);
        readonly Dictionary<string, float> zooms =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, float> zoomsPorId =
            new Dictionary<string, float>(StringComparer.Ordinal);
        static readonly Encoding Utf8SemBom = new UTF8Encoding(false);

        public static string Caminho()
        {
            string raiz = Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData);
            string dir = Path.Combine(raiz, "Kwall");
            Directory.CreateDirectory(dir);
            string atual = Path.Combine(dir, "config.txt");
            string dirAntigo = Path.Combine(raiz, "KaelithWall");
            string antigo = Path.Combine(dirAntigo, "config.txt");
            if (!File.Exists(atual) && File.Exists(antigo))
            {
                try { File.Move(antigo, atual); }
                catch
                {
                    File.Copy(antigo, atual, false);
                    File.Delete(antigo);
                }
            }
            if (File.Exists(atual) && File.Exists(antigo))
                File.Delete(antigo);
            try
            {
                if (Directory.Exists(dirAntigo) &&
                    Directory.GetFileSystemEntries(dirAntigo).Length == 0)
                    Directory.Delete(dirAntigo);
            }
            catch { }
            return atual;
        }

        public static Config Carregar()
        {
            return CarregarDe(Caminho(), true);
        }

        static Config CarregarDe(string caminho, bool restaurar)
        {
            Config c;
            if (TentarCarregar(caminho, out c)) return Preparar(c);

            string backup = caminho + ".bak";
            if (TentarCarregar(backup, out c))
            {
                if (restaurar) RestaurarBackup(backup, caminho);
                return Preparar(c);
            }

            if (File.Exists(caminho) || File.Exists(backup))
                Diagnostico.Registrar("configuracao",
                    new InvalidDataException("A configuracao e sua reserva estao invalidas."));
            return Preparar(new Config());
        }

        static bool TentarCarregar(string caminho, out Config c)
        {
            c = new Config();
            try
            {
                if (!File.Exists(caminho)) return false;
                string conteudo = File.ReadAllText(caminho, Encoding.UTF8);
                if (!IntegridadeValida(conteudo)) return false;
                bool temPasta = false, temIntervalo = false, temAleatorio = false;
                string[] linhas = conteudo.Split(new[] { "\r\n", "\n" },
                    StringSplitOptions.None);
                foreach (string linha in linhas)
                {
                    int igual = linha.IndexOf('=');
                    if (igual <= 0) continue;
                    string chave = linha.Substring(0, igual).Trim();
                    string valor = linha.Substring(igual + 1).Trim();
                    try
                    {
                        switch (chave)
                        {
                            case "pasta": c.Pasta = valor; temPasta = true; break;
                            case "intervalo":
                                temIntervalo = int.TryParse(valor, out c.Intervalo); break;
                            case "aleatorio":
                                c.Aleatorio = (valor == "1"); temAleatorio = true; break;
                            case "pausado": c.Pausado = (valor == "1"); break;
                            case "subpastas": c.Subpastas = (valor == "1"); break;
                            case "ajuste": int.TryParse(valor, out c.Ajuste); break;
                            case "atual": c.Atual = valor; break;
                            case "memoria_exibicao": c.MemoriaExibicao = (valor == "1"); break;
                            case "randomizacao": int.TryParse(valor, out c.VersaoRandomizacao); break;
                            case "posicoes_identificadas":
                                c.PosicoesIdentificadas = (valor == "1"); break;
                            case "inicio_windows_definido":
                                c.InicioWindowsDefinido = (valor == "1"); break;
                            case "iniciar_windows":
                                c.IniciarWindows = (valor == "1"); break;
                            case "ordem_aleatoria":
                                c.OrdemAleatoria.Add(Encoding.UTF8.GetString(
                                    Convert.FromBase64String(valor)));
                                break;
                            case "exibida":
                                c.ExibidasNaRodada.Add(Encoding.UTF8.GetString(
                                    Convert.FromBase64String(valor)));
                                break;
                            case "recente":
                                c.HistoricoRecente.Add(Encoding.UTF8.GetString(
                                    Convert.FromBase64String(valor)));
                                break;
                            case "rodada_anterior":
                                c.RodadaAnterior.Add(Encoding.UTF8.GetString(
                                    Convert.FromBase64String(valor)));
                                break;
                            case "pasta_recente":
                                c.PastasRecentes.Add(Encoding.UTF8.GetString(
                                    Convert.FromBase64String(valor)));
                                break;
                            case "posicao":
                                LerPosicao(valor, c.posicoes, true); break;
                            case "posicao_id":
                                LerPosicao(valor, c.posicoesPorId, false); break;
                            case "zoom":
                                LerZoom(valor, c.zooms, true); break;
                            case "zoom_id":
                                LerZoom(valor, c.zoomsPorId, false); break;
                        }
                    }
                    catch (Exception e) { Diagnostico.Registrar("linha-configuracao", e); }
                }
                return temPasta && temIntervalo && temAleatorio;
            }
            catch (Exception e)
            {
                Diagnostico.Registrar("carregar-configuracao", e);
                return false;
            }
        }

        static void LerPosicao(string valor, Dictionary<string, PointF> destino,
            bool caminhoCodificado)
        {
            string[] partes = valor.Split('|');
            float x, y;
            if (partes.Length != 3 ||
                !float.TryParse(partes[1], NumberStyles.Float,
                    CultureInfo.InvariantCulture, out x) ||
                !float.TryParse(partes[2], NumberStyles.Float,
                    CultureInfo.InvariantCulture, out y)) return;
            string chave = caminhoCodificado
                ? Encoding.UTF8.GetString(Convert.FromBase64String(partes[0]))
                : partes[0];
            destino[chave] = new PointF(x, y);
        }

        static void LerZoom(string valor, Dictionary<string, float> destino,
            bool caminhoCodificado)
        {
            string[] partes = valor.Split('|');
            float zoom;
            if (partes.Length != 2 ||
                !float.TryParse(partes[1], NumberStyles.Float,
                    CultureInfo.InvariantCulture, out zoom)) return;
            string chave = caminhoCodificado
                ? Encoding.UTF8.GetString(Convert.FromBase64String(partes[0]))
                : partes[0];
            destino[chave] = zoom;
        }

        static bool IntegridadeValida(string conteudo)
        {
            if (!conteudo.StartsWith("formato=2", StringComparison.Ordinal))
                return !string.IsNullOrWhiteSpace(conteudo);
            int indice = conteudo.LastIndexOf("integridade=", StringComparison.Ordinal);
            if (indice <= 0 || conteudo[indice - 1] != '\n') return false;
            string esperado = conteudo.Substring(indice + "integridade=".Length)
                .TrimEnd('\r', '\n');
            if (esperado.IndexOf('\r') >= 0 || esperado.IndexOf('\n') >= 0) return false;
            return string.Equals(esperado, Hash(conteudo.Substring(0, indice)),
                StringComparison.Ordinal);
        }

        static string Hash(string texto)
        {
            using (SHA256 sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(Utf8SemBom.GetBytes(texto)));
        }

        static void RestaurarBackup(string backup, string caminho)
        {
            string temporario = caminho + ".recuperacao";
            try
            {
                File.Copy(backup, temporario, true);
                if (File.Exists(caminho)) File.Replace(temporario, caminho, null, true);
                else File.Move(temporario, caminho);
                Diagnostico.Registrar("configuracao",
                    new InvalidDataException("Configuracao restaurada automaticamente da reserva valida."));
            }
            catch (Exception e) { Diagnostico.Registrar("restaurar-configuracao", e); }
            finally { try { File.Delete(temporario); } catch { } }
        }

        static Config Preparar(Config c)
        {
            if (c.Intervalo < 5) c.Intervalo = 5;
            if (c.VersaoRandomizacao < 4)
            {
                c.OrdemAleatoria.Clear();
                c.VersaoRandomizacao = 4;
            }
            if (c.HistoricoRecente.Count == 0)
                c.HistoricoRecente.AddRange(c.ExibidasNaRodada);
            if (!string.IsNullOrEmpty(c.Pasta)) c.LembrarPasta(c.Pasta);
            if (!c.PosicoesIdentificadas)
            {
                foreach (KeyValuePair<string, PointF> p in c.posicoes)
                {
                    string identidade = IdentidadeImagem(p.Key);
                    if (identidade != null) c.posicoesPorId[identidade] = p.Value;
                }
                c.PosicoesIdentificadas = true;
            }
            return c;
        }

        public void Salvar()
        {
            SalvarEm(Caminho());
        }

        void SalvarEm(string caminho)
        {
            try
            {
                lock (this)
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("formato=2");
                    sb.AppendLine("pasta=" + Pasta);
                    sb.AppendLine("intervalo=" + Intervalo.ToString());
                    sb.AppendLine("aleatorio=" + (Aleatorio ? "1" : "0"));
                    sb.AppendLine("pausado=" + (Pausado ? "1" : "0"));
                    sb.AppendLine("subpastas=" + (Subpastas ? "1" : "0"));
                    sb.AppendLine("ajuste=" + Ajuste.ToString());
                    sb.AppendLine("atual=" + Atual);
                    sb.AppendLine("memoria_exibicao=" + (MemoriaExibicao ? "1" : "0"));
                    sb.AppendLine("randomizacao=" + VersaoRandomizacao.ToString());
                    sb.AppendLine("posicoes_identificadas=" +
                        (PosicoesIdentificadas ? "1" : "0"));
                    sb.AppendLine("inicio_windows_definido=" +
                        (InicioWindowsDefinido ? "1" : "0"));
                    sb.AppendLine("iniciar_windows=" + (IniciarWindows ? "1" : "0"));
                    foreach (string arquivo in OrdemAleatoria)
                        sb.AppendLine("ordem_aleatoria=" + Codificar(arquivo));
                    foreach (string arquivo in ExibidasNaRodada)
                        sb.AppendLine("exibida=" + Codificar(arquivo));
                    foreach (string arquivo in HistoricoRecente)
                        sb.AppendLine("recente=" + Codificar(arquivo));
                    foreach (string arquivo in RodadaAnterior)
                        sb.AppendLine("rodada_anterior=" + Codificar(arquivo));
                    foreach (string pasta in PastasRecentes)
                        sb.AppendLine("pasta_recente=" + Codificar(pasta));
                    foreach (KeyValuePair<string, PointF> p in posicoes)
                        EscreverPosicao(sb, "posicao", Codificar(p.Key), p.Value);
                    foreach (KeyValuePair<string, PointF> p in posicoesPorId)
                        EscreverPosicao(sb, "posicao_id", p.Key, p.Value);
                    foreach (KeyValuePair<string, float> z in zooms)
                        EscreverZoom(sb, "zoom", Codificar(z.Key), z.Value);
                    foreach (KeyValuePair<string, float> z in zoomsPorId)
                        EscreverZoom(sb, "zoom_id", z.Key, z.Value);
                    string corpo = sb.ToString();
                    string completo = corpo + "integridade=" + Hash(corpo) +
                        Environment.NewLine;
                    GravarAtomico(caminho, completo);
                }
            }
            catch (Exception e) { Diagnostico.Registrar("salvar-configuracao", e); }
        }

        static string Codificar(string valor)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(valor));
        }

        static void EscreverPosicao(StringBuilder sb, string chave,
            string arquivo, PointF valor)
        {
            sb.AppendLine(chave + "=" + arquivo + "|" +
                valor.X.ToString("R", CultureInfo.InvariantCulture) + "|" +
                valor.Y.ToString("R", CultureInfo.InvariantCulture));
        }

        static void EscreverZoom(StringBuilder sb, string chave,
            string arquivo, float valor)
        {
            sb.AppendLine(chave + "=" + arquivo + "|" +
                valor.ToString("R", CultureInfo.InvariantCulture));
        }

        static void GravarAtomico(string caminho, string conteudo)
        {
            string temporario = caminho + ".tmp";
            string backup = caminho + ".bak";
            Directory.CreateDirectory(Path.GetDirectoryName(caminho));
            try
            {
                using (FileStream arquivo = new FileStream(temporario, FileMode.Create,
                    FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                using (StreamWriter escritor = new StreamWriter(arquivo, Utf8SemBom))
                {
                    escritor.Write(conteudo);
                    escritor.Flush();
                    arquivo.Flush(true);
                }
                if (File.Exists(caminho))
                    File.Replace(temporario, caminho, backup, true);
                else
                {
                    File.Move(temporario, caminho);
                    File.Copy(caminho, backup, true);
                }
            }
            finally { try { File.Delete(temporario); } catch { } }
        }

        public PointF? PosicaoDe(string caminho)
        {
            float zoom;
            return EnquadramentoDe(caminho, out zoom);
        }

        public PointF? EnquadramentoDe(string caminho, out float zoom)
        {
            PointF posicao;
            bool temPosicao = posicoes.TryGetValue(caminho, out posicao);
            bool temZoom = zooms.TryGetValue(caminho, out zoom);
            if (!temZoom) zoom = 1f;

            if ((!temPosicao && posicoesPorId.Count > 0) ||
                (!temZoom && zoomsPorId.Count > 0))
            {
                string identidade = IdentidadeImagem(caminho);
                if (identidade != null)
                {
                    PointF posicaoId;
                    float zoomId;
                    if (!temPosicao && posicoesPorId.TryGetValue(identidade, out posicaoId))
                    {
                        posicao = posicaoId;
                        posicoes[caminho] = posicao;
                        temPosicao = true;
                    }
                    if (!temZoom && zoomsPorId.TryGetValue(identidade, out zoomId))
                    {
                        zoom = zoomId;
                        zooms[caminho] = zoom;
                    }
                }
            }
            return temPosicao ? (PointF?)posicao : null;
        }

        public void GuardarPosicao(string caminho, PointF valor)
        {
            GuardarEnquadramento(caminho, valor, 1f);
        }

        public void GuardarEnquadramento(string caminho, PointF valor, float zoom)
        {
            posicoes[caminho] = valor;
            zooms[caminho] = zoom;
            string identidade = IdentidadeImagem(caminho);
            if (identidade != null)
            {
                posicoesPorId[identidade] = valor;
                zoomsPorId[identidade] = zoom;
            }
        }

        static string IdentidadeImagem(string caminho)
        {
            try
            {
                using (SHA256 sha = SHA256.Create())
                using (FileStream arquivo = File.OpenRead(caminho))
                    return Convert.ToBase64String(sha.ComputeHash(arquivo));
            }
            catch { return null; }
        }

        public void MarcarExibida(string caminho)
        {
            if (!ExibidasNaRodada.Exists(delegate(string p) {
                return string.Equals(p, caminho, StringComparison.OrdinalIgnoreCase);
            })) ExibidasNaRodada.Add(caminho);
            for (int i = OrdemAleatoria.Count - 1; i >= 0; i--)
                if (string.Equals(OrdemAleatoria[i], caminho,
                    StringComparison.OrdinalIgnoreCase))
                    OrdemAleatoria.RemoveAt(i);
            for (int i = HistoricoRecente.Count - 1; i >= 0; i--)
                if (string.Equals(HistoricoRecente[i], caminho,
                    StringComparison.OrdinalIgnoreCase))
                    HistoricoRecente.RemoveAt(i);
            HistoricoRecente.Add(caminho);
            while (HistoricoRecente.Count > 512) HistoricoRecente.RemoveAt(0);
        }

        public void LembrarPasta(string pasta)
        {
            for (int i = PastasRecentes.Count - 1; i >= 0; i--)
                if (string.Equals(PastasRecentes[i], pasta,
                    StringComparison.OrdinalIgnoreCase))
                    PastasRecentes.RemoveAt(i);
            PastasRecentes.Insert(0, pasta);
        }

        public static bool TestarRecuperacao()
        {
            string dir = Path.Combine(Path.GetTempPath(), "Kwall-teste-" +
                Guid.NewGuid().ToString("N"));
            string caminho = Path.Combine(dir, "config.txt");
            string imagem = Path.Combine(dir, "imagem.bin");
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(imagem, "imagem de teste", Utf8SemBom);
                Config original = new Config();
                original.Pasta = dir;
                original.Intervalo = 15;
                original.InicioWindowsDefinido = true;
                original.IniciarWindows = true;
                original.GuardarEnquadramento(imagem,
                    new PointF(0.2f, 0.8f), 1.35f);
                original.SalvarEm(caminho);
                original.Intervalo = 20;
                original.SalvarEm(caminho);
                File.WriteAllText(caminho, "", Utf8SemBom);

                Config recuperada = CarregarDe(caminho, false);
                float zoom;
                PointF? posicao = recuperada.EnquadramentoDe(imagem, out zoom);
                return recuperada.InicioWindowsDefinido && recuperada.IniciarWindows &&
                    recuperada.Intervalo == 15 && posicao.HasValue &&
                    posicao.Value == new PointF(0.2f, 0.8f) &&
                    Math.Abs(zoom - 1.35f) < 0.001f;
            }
            catch { return false; }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
                catch { }
            }
        }
    }

    sealed class EditorPosicao : Form
    {
        Image imagem;
        PointF posicao;
        float zoom;
        Point ultimoMouse;
        bool arrastando;
        readonly Button aplicar;
        readonly Button cancelar;

        public PointF Posicao { get { return posicao; } }
        public float Zoom { get { return zoom; } }
        public event Action<int> Navegar;

        public EditorPosicao(Image imagemAtual, PointF posicaoAtual, float zoomAtual)
        {
            imagem = imagemAtual;
            posicao = posicaoAtual;
            zoom = zoomAtual;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = Screen.PrimaryScreen.Bounds;
            TopMost = true;
            ShowInTaskbar = false;
            KeyPreview = true;
            DoubleBuffered = true;
            BackColor = Color.Black;
            Cursor = Cursors.SizeAll;

            aplicar = new Button();
            aplicar.Text = "Aplicar";
            aplicar.Size = new Size(96, 34);
            aplicar.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            aplicar.Cursor = Cursors.Default;
            aplicar.UseVisualStyleBackColor = false;
            aplicar.FlatStyle = FlatStyle.Flat;
            aplicar.FlatAppearance.BorderColor = Color.FromArgb(117, 168, 255);
            aplicar.BackColor = Color.FromArgb(47, 111, 214);
            aplicar.ForeColor = Color.White;
            aplicar.Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold);
            aplicar.AccessibleName = "Aplicar enquadramento";
            aplicar.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(aplicar);

            cancelar = new Button();
            cancelar.Text = "Cancelar";
            cancelar.Size = new Size(96, 34);
            cancelar.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            cancelar.Cursor = Cursors.Default;
            cancelar.UseVisualStyleBackColor = false;
            cancelar.FlatStyle = FlatStyle.Flat;
            cancelar.FlatAppearance.BorderColor = Color.FromArgb(130, 130, 136);
            cancelar.BackColor = Color.FromArgb(48, 48, 52);
            cancelar.ForeColor = Color.White;
            cancelar.Font = SystemFonts.MessageBoxFont;
            cancelar.AccessibleName = "Cancelar ajuste manual";
            cancelar.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancelar);

            AcceptButton = aplicar;
            CancelButton = cancelar;
            PosicionarBotoes();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            Focus();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            PosicionarBotoes();
            Invalidate();
        }

        void PosicionarBotoes()
        {
            if (aplicar == null || cancelar == null) return;
            cancelar.Location = new Point(ClientSize.Width - cancelar.Width - 24,
                ClientSize.Height - cancelar.Height - 22);
            aplicar.Location = new Point(cancelar.Left - aplicar.Width - 10, cancelar.Top);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Rectangle destino = Enquadramento.Manual(imagem.Size, ClientSize, posicao, zoom);
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            e.Graphics.DrawImage(imagem, destino);

            Rectangle faixa = new Rectangle(0, ClientSize.Height - 78, ClientSize.Width, 78);
            using (Brush fundo = new SolidBrush(Color.FromArgb(185, 18, 18, 20)))
                e.Graphics.FillRectangle(fundo, faixa);
            using (Brush texto = new SolidBrush(Color.White))
                e.Graphics.DrawString("Arraste para posicionar  •  Rodinha: zoom  •  ←/→: anterior/próximo  •  Enter: aplicar  •  Esc: cancelar" +
                    "  •  Zoom " + Math.Round(zoom * 100f).ToString() + "%",
                    SystemFonts.MessageBoxFont, texto, new PointF(24, ClientSize.Height - 50));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            arrastando = true;
            ultimoMouse = e.Location;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!arrastando) return;
            Rectangle r = Enquadramento.Manual(imagem.Size, ClientSize, posicao, zoom);
            int sobraX = ClientSize.Width - r.Width;
            int sobraY = ClientSize.Height - r.Height;
            int x = Math.Max(Math.Min(0, sobraX),
                Math.Min(Math.Max(0, sobraX), r.X + e.X - ultimoMouse.X));
            int y = Math.Max(Math.Min(0, sobraY),
                Math.Min(Math.Max(0, sobraY), r.Y + e.Y - ultimoMouse.Y));
            posicao = new PointF(
                sobraX == 0 ? 0.5f : x / (float)sobraX,
                sobraY == 0 ? 0.5f : y / (float)sobraY);
            ultimoMouse = e.Location;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            arrastando = false;
            Capture = false;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            zoom = Enquadramento.AjustarZoom(imagem.Size, ClientSize, zoom, e.Delta);
            Invalidate();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Left || keyData == Keys.Right)
            {
                Action<int> navegar = Navegar;
                if (navegar != null) navegar(keyData == Keys.Left ? -1 : 1);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        public void TrocarImagem(Image novaImagem, PointF novaPosicao, float novoZoom)
        {
            Image anterior = imagem;
            imagem = novaImagem;
            posicao = novaPosicao;
            zoom = novoZoom;
            if (anterior != null) anterior.Dispose();
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && imagem != null)
            {
                imagem.Dispose();
                imagem = null;
            }
            base.Dispose(disposing);
        }
    }

    sealed class Bandeja : ApplicationContext
    {
        static readonly string[] Extensoes =
            { ".jpg", ".jpeg", ".jfif", ".png", ".bmp", ".gif", ".tif", ".tiff", ".dib" };

        readonly Config cfg;
        readonly NotifyIcon icone;
        readonly System.Windows.Forms.Timer relogio;
        readonly System.Windows.Forms.Timer vigiaMenu;
        readonly SynchronizationContext linhaPrincipal;
        readonly RandomNumberGenerator sorte = RandomNumberGenerator.Create();
        readonly EventWaitHandle eventoMenu;
        readonly RegisteredWaitHandle esperaMenu;
        readonly bool teste;   // em autoteste nao mexe no papel de parede de verdade

        List<string> ordem = new List<string>();
        int pos = -1;
        int trocando;              // trava simples: 0 livre, 1 ocupado
        int reaplicar;             // guarda o ultimo pedido feito durante uma troca
        int liberado;
        int totalImagens;
        bool mouseLiberadoDepoisDeAbrir;
        string erroUltimo = "";

        ToolStripMenuItem itemAtual, itemPausar, itemAleatorio, itemSequencia, itemSubpastas;
        ToolStripMenuItem menuIntervalo, menuAjuste, menuPastasRecentes;

        public Bandeja() : this(false, false) { }

        public Bandeja(bool modoTeste) : this(modoTeste, false) { }

        public Bandeja(bool modoTeste, bool abrirMenu)
        {
            teste = modoTeste;
            linhaPrincipal = SynchronizationContext.Current;
            cfg = Config.Carregar();

            icone = new NotifyIcon();
            icone.Icon = CriarIcone();
            icone.Text = "Kwall";
            icone.Visible = !teste;
            icone.DoubleClick += delegate { Trocar(+1); };
            icone.ContextMenuStrip = MontarMenu();

            bool eventoNovo;
            eventoMenu = new EventWaitHandle(false, EventResetMode.AutoReset,
                ControleRemoto.EventoMenu, out eventoNovo);
            esperaMenu = ThreadPool.RegisterWaitForSingleObject(eventoMenu,
                delegate(object estado, bool expirou)
                {
                    if (!expirou && linhaPrincipal != null)
                        linhaPrincipal.Post(delegate { MostrarMenu(); }, null);
                }, null, Timeout.Infinite, false);

            relogio = new System.Windows.Forms.Timer();
            relogio.Tick += delegate { Trocar(+1); };
            vigiaMenu = new System.Windows.Forms.Timer();
            vigiaMenu.Interval = 50;
            vigiaMenu.Tick += delegate { FecharMenuAoClicarFora(); };

            Varrer();
            // Comeca de onde parou, sem trocar o wallpaper ja na tela.
            if (!string.IsNullOrEmpty(cfg.Atual))
            {
                int i = ordem.IndexOf(cfg.Atual);
                if (i >= 0) pos = i;
            }

            if (!teste && (string.IsNullOrEmpty(cfg.Pasta) || !Directory.Exists(cfg.Pasta)))
                EscolherPasta(null, null);

            Aplicar();
            if (abrirMenu && linhaPrincipal != null)
                linhaPrincipal.Post(delegate { MostrarMenu(); }, null);
        }

        void MostrarMenu()
        {
            if (!teste && icone.ContextMenuStrip != null)
            {
                icone.ContextMenuStrip.Show(Cursor.Position);
                Nativo.SetForegroundWindow(icone.ContextMenuStrip.Handle);
                mouseLiberadoDepoisDeAbrir = false;
                vigiaMenu.Start();
            }
        }

        void FecharMenuAoClicarFora()
        {
            ContextMenuStrip menu = icone.ContextMenuStrip;
            if (menu == null || !menu.Visible)
            {
                vigiaMenu.Stop();
                return;
            }
            short esquerdo = Nativo.GetAsyncKeyState(0x01);
            short direito = Nativo.GetAsyncKeyState(0x02);
            short meio = Nativo.GetAsyncKeyState(0x04);
            int estadoMouse = (ushort)esquerdo | (ushort)direito | (ushort)meio;
            bool pressionado = (estadoMouse & 0x8000) != 0;
            bool clicou = (estadoMouse & 0x0001) != 0 || pressionado;
            if (!mouseLiberadoDepoisDeAbrir)
            {
                if (!pressionado) mouseLiberadoDepoisDeAbrir = true;
                return;
            }
            if (DeveFecharMenu(mouseLiberadoDepoisDeAbrir, clicou,
                CursorDentro(menu, Cursor.Position)))
                menu.Close(ToolStripDropDownCloseReason.AppFocusChange);
        }

        static bool DeveFecharMenu(bool mouseLiberado, bool clicou, bool cursorDentro)
        {
            return mouseLiberado && clicou && !cursorDentro;
        }

        static bool CursorDentro(ToolStripDropDown menu, Point cursor)
        {
            if (menu.Visible && menu.Bounds.Contains(cursor)) return true;
            foreach (ToolStripItem item in menu.Items)
            {
                ToolStripDropDownItem submenu = item as ToolStripDropDownItem;
                if (submenu != null && submenu.HasDropDownItems && submenu.DropDown.Visible &&
                    CursorDentro(submenu.DropDown, cursor)) return true;
            }
            return false;
        }

        // ---------- menu ----------

        ContextMenuStrip MontarMenu()
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.ShowImageMargin = false;

            itemAtual = new ToolStripMenuItem("(nenhuma imagem)");
            itemAtual.Enabled = false;
            m.Items.Add(itemAtual);
            m.Items.Add(new ToolStripSeparator());

            m.Items.Add(Item("Pro&ximo", delegate { Trocar(+1); }));
            m.Items.Add(Item("&Anterior", delegate { Trocar(-1); }));
            itemPausar = Item("&Pausar", delegate { AlternarPausa(); });
            m.Items.Add(itemPausar);
            m.Items.Add(new ToolStripSeparator());

            m.Items.Add(Item("Abrir &local da imagem", delegate { AbrirLocal(); }));
            m.Items.Add(new ToolStripSeparator());

            itemAleatorio = Item("Ordem a&leatoria", delegate { DefinirOrdem(true); });
            itemSequencia = Item("Ordem em &sequencia", delegate { DefinirOrdem(false); });
            m.Items.Add(itemAleatorio);
            m.Items.Add(itemSequencia);
            m.Items.Add(new ToolStripSeparator());

            menuIntervalo = new ToolStripMenuItem("&Intervalo");
            AddIntervalo(10, "10 segundos");
            AddIntervalo(15, "15 segundos");
            AddIntervalo(20, "20 segundos");
            AddIntervalo(30, "30 segundos");
            AddIntervalo(60, "1 minuto");
            AddIntervalo(300, "5 minutos");
            AddIntervalo(600, "10 minutos");
            AddIntervalo(1800, "30 minutos");
            AddIntervalo(3600, "1 hora");
            m.Items.Add(menuIntervalo);

            menuAjuste = new ToolStripMenuItem("A&juste na tela");
            AddAjuste(Ajuste.Preencher, "Preencher (corte central, sem barras)");
            AddAjuste(Ajuste.Ajustar, "Ajustar (imagem inteira, centralizada)");
            AddAjuste(Ajuste.Esticar, "Esticar (sem corte, pode deformar)");
            AddAjuste(Ajuste.Centralizar, "Centralizar (tamanho original, pode vazar)");
            m.Items.Add(menuAjuste);
            m.Items.Add(Item("Ajustar &manualmente...", delegate { AjustarManualmente(); }));

            m.Items.Add(Item("Escolher &pasta...", EscolherPasta));
            menuPastasRecentes = new ToolStripMenuItem("Pastas &recentes");
            menuPastasRecentes.DropDownOpening += delegate { MontarPastasRecentes(); };
            m.Items.Add(menuPastasRecentes);
            itemSubpastas = Item("Incluir subpastas", delegate
            {
                cfg.Subpastas = !cfg.Subpastas;
                cfg.Salvar();
                Varrer();
                Atualizar();
            });
            m.Items.Add(itemSubpastas);
            m.Items.Add(Item("&Recarregar pasta", delegate { Varrer(); Atualizar(); }));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Item("Sai&r", delegate { Sair(); }));
            return m;
        }

        static ToolStripMenuItem Item(string texto, EventHandler acao)
        {
            ToolStripMenuItem i = new ToolStripMenuItem(texto);
            i.Click += acao;
            return i;
        }

        void AddIntervalo(int segundos, string texto)
        {
            int s = segundos;
            ToolStripMenuItem i = Item(texto, delegate
            {
                cfg.Intervalo = s;
                cfg.Salvar();
                Atualizar();
            });
            i.Tag = s;
            menuIntervalo.DropDownItems.Add(i);
        }

        void AddAjuste(int modo, string texto)
        {
            int a = modo;
            ToolStripMenuItem i = Item(texto, delegate
            {
                cfg.Ajuste = a;
                cfg.Salvar();
                Aplicar();
                Atualizar();
            });
            i.Tag = a;
            menuAjuste.DropDownItems.Add(i);
        }

        void Atualizar()
        {
            string nome = ArquivoAtual();
            int progresso = pos + 1;
            if (cfg.Aleatorio && !string.IsNullOrEmpty(nome))
            {
                lock (cfg)
                {
                    bool atualJaExibido = cfg.ExibidasNaRodada.Exists(delegate(string p) {
                        return string.Equals(p, nome, StringComparison.OrdinalIgnoreCase);
                    });
                    progresso = ProgressoAleatorio(totalImagens,
                        cfg.ExibidasNaRodada.Count, atualJaExibido);
                }
            }
            itemAtual.Text = string.IsNullOrEmpty(nome)
                ? (string.IsNullOrEmpty(erroUltimo) ? "(nenhuma imagem na pasta)" : erroUltimo)
                : Path.GetFileName(nome) + "   (" + progresso + "/" + totalImagens + ")";

            itemPausar.Text = cfg.Pausado ? "Re&tomar" : "&Pausar";
            itemAleatorio.Checked = cfg.Aleatorio;
            itemSequencia.Checked = !cfg.Aleatorio;
            itemSubpastas.Checked = cfg.Subpastas;

            foreach (ToolStripItem i in menuIntervalo.DropDownItems)
            {
                ToolStripMenuItem mi = i as ToolStripMenuItem;
                if (mi != null) mi.Checked = ((int)mi.Tag == cfg.Intervalo);
            }
            foreach (ToolStripItem i in menuAjuste.DropDownItems)
            {
                ToolStripMenuItem mi = i as ToolStripMenuItem;
                if (mi != null) mi.Checked = ((int)mi.Tag == cfg.Ajuste);
            }

            string dica = "Kwall" + (cfg.Pausado ? " (pausado)" : "");
            if (!string.IsNullOrEmpty(nome)) dica += "\n" + Path.GetFileName(nome);
            if (dica.Length > 63) dica = dica.Substring(0, 63);
            icone.Text = dica;

            // O relogio so corre quando ha mais de uma imagem e nao esta pausado.
            bool deveCorrer = !cfg.Pausado && ordem.Count > 1;
            relogio.Interval = Math.Max(5, cfg.Intervalo) * 1000;
            relogio.Enabled = deveCorrer;
        }

        static int ProgressoAleatorio(int total, int exibidas, bool atualJaExibido)
        {
            return Math.Min(total, exibidas + (atualJaExibido ? 0 : 1));
        }

        // ---------- lista de imagens ----------

        static bool Suportado(string caminho)
        {
            string ext = Path.GetExtension(caminho).ToLowerInvariant();
            for (int i = 0; i < Extensoes.Length; i++)
                if (Extensoes[i] == ext) return true;
            return false;
        }

        void Embaralhar(List<string> lista, string evitarNoInicio)
        {
            if (lista.Count < 2) return;
            for (int i = lista.Count - 1; i > 0; i--)
            {
                int j = Sortear(i + 1);
                string t = lista[i]; lista[i] = lista[j]; lista[j] = t;
            }
            if (evitarNoInicio != null && string.Equals(lista[0], evitarNoInicio,
                StringComparison.OrdinalIgnoreCase))
            {
                int troca = 1 + Sortear(lista.Count - 1);
                string t = lista[0]; lista[0] = lista[troca]; lista[troca] = t;
            }
        }

        void AfastarRecentesDoInicio(List<string> lista, List<string> historico)
        {
            int alvo = lista.Count / 4;
            if (alvo == 0 || historico.Count == 0) return;
            HashSet<string> disponiveis = new HashSet<string>(
                lista, StringComparer.OrdinalIgnoreCase);
            HashSet<string> recentes = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            for (int i = historico.Count - 1; i >= 0 && recentes.Count < alvo; i--)
                if (disponiveis.Contains(historico[i])) recentes.Add(historico[i]);
            List<string> distantes = new List<string>();
            List<string> cauda = new List<string>();
            foreach (string arquivo in lista)
                if (recentes.Contains(arquivo)) cauda.Add(arquivo);
                else distantes.Add(arquivo);
            if (distantes.Count < alvo) return;
            List<string> restante = distantes.GetRange(alvo, distantes.Count - alvo);
            restante.AddRange(cauda);
            Embaralhar(restante, null);
            lista.Clear();
            lista.AddRange(distantes.GetRange(0, alvo));
            lista.AddRange(restante);
        }

        static bool RodadaDiferente(List<string> candidata, List<string> anterior)
        {
            if (anterior.Count != candidata.Count || anterior.Count < 2) return true;
            HashSet<string> transicoes = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < anterior.Count; i++)
            {
                if (string.Equals(candidata[i], anterior[i],
                    StringComparison.OrdinalIgnoreCase)) return false;
                if (i > 0) transicoes.Add(anterior[i - 1] + "\0" + anterior[i]);
            }
            for (int i = 1; i < candidata.Count; i++)
                if (transicoes.Contains(candidata[i - 1] + "\0" + candidata[i]))
                    return false;
            return true;
        }

        void PrepararNovaRodada(List<string> restantes, string atual,
            List<string> anterior, List<string> historico)
        {
            List<string> candidata = new List<string>();
            for (int tentativa = 0; tentativa < 256; tentativa++)
            {
                Embaralhar(restantes, atual);
                AfastarRecentesDoInicio(restantes, historico);
                candidata.Clear();
                if (atual != null) candidata.Add(atual);
                candidata.AddRange(restantes);
                if (RodadaDiferente(candidata, anterior)) return;
            }

            // Fallback deterministico: para colecoes grandes nunca deve ser
            // necessario, mas impede depender de sorte para cumprir a garantia.
            List<string> baseReversa = new List<string>(restantes);
            baseReversa.Reverse();
            for (int deslocamento = 0; deslocamento < baseReversa.Count; deslocamento++)
            {
                restantes.Clear();
                for (int i = 0; i < baseReversa.Count; i++)
                    restantes.Add(baseReversa[(i + deslocamento) % baseReversa.Count]);
                AfastarRecentesDoInicio(restantes, historico);
                candidata.Clear();
                if (atual != null) candidata.Add(atual);
                candidata.AddRange(restantes);
                if (RodadaDiferente(candidata, anterior)) return;
            }
        }

        int Sortear(int limite)
        {
            byte[] bytes = new byte[4];
            uint teto = uint.MaxValue - (uint.MaxValue % (uint)limite);
            uint valor;
            do { sorte.GetBytes(bytes); valor = BitConverter.ToUInt32(bytes, 0); }
            while (valor >= teto);
            return (int)(valor % (uint)limite);
        }

        static int IndiceDe(List<string> lista, string caminho)
        {
            if (caminho == null) return -1;
            for (int i = 0; i < lista.Count; i++)
                if (string.Equals(lista[i], caminho, StringComparison.OrdinalIgnoreCase))
                    return i;
            return -1;
        }

        void Varrer()
        {
            string atual = ArquivoAtual();
            if (atual == null) atual = cfg.Atual;
            List<string> achados = new List<string>();
            erroUltimo = "";
            try
            {
                if (Directory.Exists(cfg.Pasta))
                {
                    SearchOption opcao = cfg.Subpastas
                        ? SearchOption.AllDirectories
                        : SearchOption.TopDirectoryOnly;
                    foreach (string p in Directory.EnumerateFiles(cfg.Pasta, "*", opcao))
                        if (Suportado(p)) achados.Add(p);
                }
                else if (!string.IsNullOrEmpty(cfg.Pasta))
                {
                    erroUltimo = "(pasta nao encontrada)";
                }
            }
            catch (Exception e) { erroUltimo = "(erro ao ler a pasta: " + e.Message + ")"; }

            achados.Sort(new OrdemNatural());
            totalImagens = achados.Count;
            lock (cfg)
            {
              if (cfg.Aleatorio)
              {
                bool novaRodada = false;
                HashSet<string> encontrados = new HashSet<string>(
                    achados, StringComparer.OrdinalIgnoreCase);
                HashSet<string> exibidas = new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase);
                List<string> exibidasOrdenadas = new List<string>();
                foreach (string p in cfg.ExibidasNaRodada)
                    if (encontrados.Contains(p) && exibidas.Add(p))
                        exibidasOrdenadas.Add(p);

                // Versoes antigas nao sabiam o que realmente chegou a tela. Comeca
                // uma rodada verificavel usando o wallpaper atual como ponto zero.
                if (!cfg.MemoriaExibicao ||
                    (achados.Count > 0 && exibidas.Count >= achados.Count))
                {
                    if (cfg.MemoriaExibicao && exibidas.Count >= achados.Count)
                    {
                        cfg.RodadaAnterior.Clear();
                        cfg.RodadaAnterior.AddRange(exibidasOrdenadas);
                    }
                    exibidas.Clear();
                    exibidasOrdenadas.Clear();
                    cfg.OrdemAleatoria.Clear();
                    cfg.MemoriaExibicao = true;
                    novaRodada = true;
                    if (atual != null && encontrados.Contains(atual))
                    {
                        exibidas.Add(atual);
                        exibidasOrdenadas.Add(atual);
                    }
                }

                cfg.ExibidasNaRodada.Clear();
                cfg.ExibidasNaRodada.AddRange(exibidasOrdenadas);
                HashSet<string> incluidos = new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase);
                List<string> preservada = new List<string>();
                foreach (string p in cfg.OrdemAleatoria)
                    if (encontrados.Contains(p) && !exibidas.Contains(p) &&
                        incluidos.Add(p)) preservada.Add(p);

                List<string> novos = new List<string>();
                foreach (string p in achados)
                    if (!exibidas.Contains(p) && incluidos.Add(p)) novos.Add(p);
                if (novaRodada)
                    PrepararNovaRodada(novos, atual,
                        cfg.RodadaAnterior, cfg.HistoricoRecente);
                else
                    Embaralhar(novos, atual);
                preservada.AddRange(novos);

                cfg.OrdemAleatoria.Clear();
                cfg.OrdemAleatoria.AddRange(preservada);
                ordem = new List<string>();
                if (atual != null && encontrados.Contains(atual) && exibidas.Contains(atual))
                    ordem.Add(atual);
                ordem.AddRange(preservada);
                if (!teste) cfg.Salvar();
              }
              else
              {
                  ordem = achados;
              }
              pos = IndiceDe(ordem, atual);
              if (pos < 0) pos = (ordem.Count > 0) ? 0 : -1;
            }
        }

        string ArquivoAtual()
        {
            if (pos < 0 || pos >= ordem.Count) return null;
            return ordem[pos];
        }

        // ---------- acoes ----------

        void Trocar(int passo)
        {
            if (!Mover(passo)) return;
            Aplicar();
            // Cada troca manual reinicia a contagem, para a proxima automatica
            // nao chegar logo depois do clique.
            if (relogio.Enabled) { relogio.Stop(); relogio.Start(); }
        }

        bool Mover(int passo)
        {
            if (ordem.Count == 0)
            {
                Varrer();
                if (ordem.Count == 0) { Atualizar(); return false; }
            }
            else if (ordem.Count == 1)
            {
                pos = 0;
            }
            else
            {
                string saindo = ArquivoAtual();
                int novo = pos + passo;
                if (novo >= ordem.Count || novo < 0)
                {
                    // Revarre antes da virada para incluir arquivos novos. No modo
                    // aleatorio, uma nova rodada so nasce depois de esgotar a atual.
                    Varrer();
                    if (ordem.Count == 0) { Atualizar(); return false; }
                    pos = IndiceDe(ordem, saindo);
                    novo = pos + passo;
                    if (novo >= 0 && novo < ordem.Count)
                    {
                        pos = novo;
                    }
                    else
                    {
                        if (cfg.Aleatorio && passo > 0)
                        {
                            Varrer();
                        }
                        pos = (passo > 0) ? 0 : ordem.Count - 1;
                    }
                }
                else
                {
                    pos = novo;
                }
            }
            return true;
        }

        void Aplicar()
        {
            Atualizar();
            string caminho = ArquivoAtual();
            if (string.IsNullOrEmpty(caminho)) return;

            if (teste)
            {
                cfg.Atual = caminho;
                cfg.MarcarExibida(caminho);
                return;
            }

            // A troca sai da linha principal: num JPEG grande o Windows pode
            // levar algumas centenas de milissegundos recodificando, e o menu
            // da bandeja nao pode congelar junto.
            if (!ReservarTroca(ref trocando, ref reaplicar)) return;
            int ajuste = cfg.Ajuste;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    PointF? posicaoManual;
                    float zoomManual;
                    lock (cfg) { posicaoManual = cfg.EnquadramentoDe(caminho, out zoomManual); }
                    Definir(caminho, ajuste, posicaoManual, zoomManual);
                    lock (cfg)
                    {
                        cfg.Atual = caminho;
                        cfg.MarcarExibida(caminho);
                        cfg.Salvar();
                    }
                }
                catch (Exception e) { Avisar("(erro ao aplicar: " + e.Message + ")"); }
                finally
                {
                    bool repetir = LiberarTroca(ref trocando, ref reaplicar);
                    if (repetir && linhaPrincipal != null)
                        linhaPrincipal.Post(delegate { Aplicar(); }, null);
                }
            });
        }

        static bool ReservarTroca(ref int trocando, ref int reaplicar)
        {
            if (Interlocked.Exchange(ref trocando, 1) == 0) return true;
            Interlocked.Exchange(ref reaplicar, 1);
            return false;
        }

        static bool LiberarTroca(ref int trocando, ref int reaplicar)
        {
            Interlocked.Exchange(ref trocando, 0);
            return Interlocked.Exchange(ref reaplicar, 0) == 1;
        }

        static void Definir(string caminho, int ajuste, PointF? posicaoManual,
            float zoomManual)
        {
            // Dois slots: nunca sobrescrever o arquivo que o Windows esta exibindo.
            string dir = Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData), "Kwall");
            Directory.CreateDirectory(dir);
            string anterior;
            using (RegistryKey desktop = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
                anterior = desktop == null ? "" : (string)desktop.GetValue("Wallpaper", "");
            string primeiro = Path.Combine(dir, "wallpaper-0.bmp");
            string pronto = string.Equals(anterior, primeiro, StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(dir, "wallpaper-1.bmp") : primeiro;
            int ajusteEfetivo = ajuste;
            using (Image imagem = Image.FromFile(caminho))
            {
                Orientar(imagem);
                Size tamanho = imagem.Size;
                Rectangle destino = new Rectangle(Point.Empty, tamanho);
                if (ajuste == Ajuste.Preencher)
                {
                    tamanho = Screen.PrimaryScreen.Bounds.Size;
                    destino = Enquadramento.Manual(imagem.Size, tamanho,
                        posicaoManual ?? new PointF(0.5f, 0.5f), zoomManual);
                    ajusteEfetivo = Ajuste.Centralizar;
                }
                using (Bitmap bmp = new Bitmap(tamanho.Width, tamanho.Height,
                    System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.Black);
                        if (ajuste == Ajuste.Preencher)
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.DrawImage(imagem, destino);
                        }
                        else CopiarPixels(g, imagem);
                    }
                    bmp.Save(pronto, System.Drawing.Imaging.ImageFormat.Bmp);
                }
            }
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", true))
            {
                if (k != null)
                {
                    k.SetValue("WallpaperStyle", ajusteEfetivo.ToString(), RegistryValueKind.String);
                    k.SetValue("TileWallpaper", "0", RegistryValueKind.String);
                    k.SetValue("WallpaperOriginX", "0", RegistryValueKind.String);
                    k.SetValue("WallpaperOriginY", "0", RegistryValueKind.String);
                }
            }
            if (!Nativo.SystemParametersInfoW(
                Nativo.SPI_SETDESKWALLPAPER, 0, pronto,
                Nativo.SPIF_UPDATEINIFILE | Nativo.SPIF_SENDCHANGE))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            LimparCacheLegado();
        }

        static void LimparCacheLegado()
        {
            string antigo = Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData), "KaelithWall");
            try
            {
                foreach (string nome in new string[] { "wallpaper-0.bmp", "wallpaper-1.bmp" })
                {
                    string arquivo = Path.Combine(antigo, nome);
                    if (File.Exists(arquivo)) File.Delete(arquivo);
                }
                if (Directory.Exists(antigo) &&
                    Directory.GetFileSystemEntries(antigo).Length == 0)
                    Directory.Delete(antigo);
            }
            catch { }
        }

        static RotateFlipType RotacaoExif(int orientacao)
        {
            switch (orientacao)
            {
                case 2: return RotateFlipType.RotateNoneFlipX;
                case 3: return RotateFlipType.Rotate180FlipNone;
                case 4: return RotateFlipType.Rotate180FlipX;
                case 5: return RotateFlipType.Rotate90FlipX;
                case 6: return RotateFlipType.Rotate90FlipNone;
                case 7: return RotateFlipType.Rotate270FlipX;
                case 8: return RotateFlipType.Rotate270FlipNone;
                default: return RotateFlipType.RotateNoneFlipNone;
            }
        }

        static void CopiarPixels(Graphics destino, Image imagem)
        {
            destino.DrawImage(imagem,
                new Rectangle(0, 0, imagem.Width, imagem.Height),
                0, 0, imagem.Width, imagem.Height, GraphicsUnit.Pixel);
        }

        static void Orientar(Image imagem)
        {
            const int tagOrientacao = 0x0112;
            if (Array.IndexOf(imagem.PropertyIdList, tagOrientacao) < 0) return;
            byte[] valor = imagem.GetPropertyItem(tagOrientacao).Value;
            if (valor.Length >= 2)
                imagem.RotateFlip(RotacaoExif(BitConverter.ToUInt16(valor, 0)));
        }

        void AjustarManualmente()
        {
            string caminho = ArquivoAtual();
            if (string.IsNullOrEmpty(caminho) || !File.Exists(caminho)) return;
            string caminhoOriginal = caminho;
            bool relogioCorria = relogio.Enabled;
            relogio.Stop();
            try
            {
                float zoom;
                PointF? posicaoManual;
                lock (cfg) { posicaoManual = cfg.EnquadramentoDe(caminho, out zoom); }
                using (EditorPosicao editor = new EditorPosicao(
                    CarregarImagemEditor(caminho),
                    posicaoManual ?? new PointF(0.5f, 0.5f), zoom))
                {
                    editor.Navegar += delegate(int passo)
                    {
                        lock (cfg)
                        {
                            cfg.GuardarEnquadramento(caminho, editor.Posicao, editor.Zoom);
                            cfg.Salvar();
                        }
                        string anterior = caminho;
                        if (!Mover(passo)) return;
                        string proximo = ArquivoAtual();
                        if (string.IsNullOrEmpty(proximo) || !File.Exists(proximo)) return;
                        try
                        {
                            Bitmap nova = CarregarImagemEditor(proximo);
                            float novoZoom;
                            PointF? novaPosicao;
                            lock (cfg)
                                novaPosicao = cfg.EnquadramentoDe(proximo, out novoZoom);
                            caminho = proximo;
                            editor.TrocarImagem(nova,
                                novaPosicao ?? new PointF(0.5f, 0.5f), novoZoom);
                        }
                        catch (Exception e)
                        {
                            int indiceAnterior = IndiceDe(ordem, anterior);
                            if (indiceAnterior >= 0) pos = indiceAnterior;
                            Diagnostico.Registrar("navegar-editor", e);
                        }
                    };
                    if (editor.ShowDialog() != DialogResult.OK)
                    {
                        int original = IndiceDe(ordem, caminhoOriginal);
                        if (original >= 0) pos = original;
                        return;
                    }
                    lock (cfg)
                    {
                        cfg.GuardarEnquadramento(caminho, editor.Posicao, editor.Zoom);
                        cfg.Ajuste = Ajuste.Preencher;
                        cfg.Salvar();
                    }
                }
                Aplicar();
            }
            catch (Exception e) { Avisar("(erro no ajuste manual: " + e.Message + ")"); }
            finally
            {
                Atualizar();
                if (!relogioCorria || cfg.Pausado) relogio.Stop();
            }
        }

        static Bitmap CarregarImagemEditor(string caminho)
        {
            using (Image arquivo = Image.FromFile(caminho))
            {
                Orientar(arquivo);
                return new Bitmap(arquivo);
            }
        }

        void Avisar(string mensagem)
        {
            if (linhaPrincipal == null) return;
            linhaPrincipal.Post(delegate { erroUltimo = mensagem; Atualizar(); }, null);
        }

        void AlternarPausa()
        {
            cfg.Pausado = !cfg.Pausado;
            if (!teste) cfg.Salvar();
            Atualizar();
        }

        void DefinirOrdem(bool aleatorio)
        {
            if (cfg.Aleatorio == aleatorio) return;
            cfg.Aleatorio = aleatorio;
            cfg.OrdemAleatoria.Clear();
            cfg.ExibidasNaRodada.Clear();
            cfg.MemoriaExibicao = false;
            if (!teste) cfg.Salvar();
            Varrer();   // reordena mantendo a imagem atual como ponto de partida
            Atualizar();
        }

        void AbrirLocal()
        {
            string caminho = ArquivoAtual();
            if (string.IsNullOrEmpty(caminho) || !File.Exists(caminho)) return;
            // /select abre a pasta com o arquivo atual ja selecionado.
            Process.Start("explorer.exe", "/select,\"" + caminho + "\"");
        }

        void EscolherPasta(object remetente, EventArgs e)
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Pasta com as imagens do papel de parede";
                d.ShowNewFolderButton = false;
                if (Directory.Exists(cfg.Pasta)) d.SelectedPath = cfg.Pasta;
                if (d.ShowDialog() != DialogResult.OK) return;
                UsarPasta(d.SelectedPath);
            }
        }

        void MontarPastasRecentes()
        {
            menuPastasRecentes.DropDownItems.Clear();
            if (cfg.PastasRecentes.Count == 0)
            {
                ToolStripMenuItem vazio = new ToolStripMenuItem("(nenhuma pasta lembrada)");
                vazio.Enabled = false;
                menuPastasRecentes.DropDownItems.Add(vazio);
                return;
            }
            foreach (string pastaSalva in cfg.PastasRecentes)
            {
                string pasta = pastaSalva;
                bool existe = Directory.Exists(pasta);
                ToolStripMenuItem item = Item(existe ? pasta : pasta + " (não encontrada)",
                    delegate { UsarPasta(pasta); });
                item.ToolTipText = pasta;
                item.Enabled = existe;
                item.Checked = string.Equals(cfg.Pasta, pasta,
                    StringComparison.OrdinalIgnoreCase);
                menuPastasRecentes.DropDownItems.Add(item);
            }
        }

        void UsarPasta(string pasta)
        {
            if (!Directory.Exists(pasta)) return;
            cfg.Pasta = pasta;
            cfg.LembrarPasta(pasta);
            cfg.Atual = "";
            cfg.OrdemAleatoria.Clear();
            cfg.ExibidasNaRodada.Clear();
            cfg.MemoriaExibicao = false;
            cfg.Salvar();
            pos = -1;
            Varrer();
            Aplicar();
        }

        void Sair()
        {
            Programa.SolicitarSaida();
            Liberar();
            ExitThread();
        }

        public void Liberar()
        {
            if (Interlocked.Exchange(ref liberado, 1) != 0) return;
            relogio.Stop();
            vigiaMenu.Stop();
            vigiaMenu.Dispose();
            esperaMenu.Unregister(null);
            eventoMenu.Dispose();
            sorte.Dispose();
            icone.Visible = false;
            icone.Dispose();
        }

        // ---------- autoteste ----------

        // Exercita a logica de verdade (varredura, ordem, proximo, anterior,
        // volta do ciclo, pausa, abrir local) sem tocar no papel de parede.
        public string Autoteste()
        {
            StringBuilder r = new StringBuilder();
            int falhas = 0;
            Action<bool, string> checar = delegate(bool ok, string oque)
            {
                if (!ok) falhas++;
                r.AppendLine((ok ? "  ok   " : "  FALHA") + "  " + oque);
            };

            r.AppendLine("Pasta: " + cfg.Pasta);
            cfg.Aleatorio = false;
            Varrer();
            int total = ordem.Count;
            r.AppendLine("Imagens encontradas: " + total);
            checar(total > 1, "a pasta tem mais de uma imagem");
            if (total < 2) { r.AppendLine("Sem imagens suficientes para testar."); return r.ToString(); }

            // Sequencia: ordem natural, igual a do Explorer.
            bool ordenado = true;
            for (int i = 1; i < ordem.Count; i++)
                if (Nativo.StrCmpLogicalW(ordem[i - 1], ordem[i]) > 0) ordenado = false;
            checar(ordenado, "modo sequencia esta em ordem natural (9 antes de 10)");

            // Proximo e anterior.
            pos = 0;
            string primeiro = ArquivoAtual();
            Trocar(+1);
            string segundo = ArquivoAtual();
            checar(pos == 1 && segundo != primeiro, "Proximo avanca uma imagem");
            Trocar(-1);
            checar(pos == 0 && ArquivoAtual() == primeiro, "Anterior volta para a imagem de antes");

            // Volta do ciclo nas duas pontas.
            pos = ordem.Count - 1;
            Trocar(+1);
            checar(pos == 0, "depois da ultima, Proximo volta para a primeira");
            pos = 0;
            Trocar(-1);
            checar(pos == ordem.Count - 1, "antes da primeira, Anterior vai para a ultima");

            // Aleatorio: o embaralhado nao perde nem repete imagem.
            DefinirOrdem(true);
            checar(ordem.Count == total, "modo aleatorio mantem a mesma quantidade de imagens");
            Dictionary<string, bool> vistos = new Dictionary<string, bool>();
            bool repetiu = false;
            foreach (string p in ordem)
            {
                if (vistos.ContainsKey(p)) repetiu = true;
                vistos[p] = true;
            }
            checar(!repetiu, "modo aleatorio nao repete imagem dentro do ciclo");
            bool mexeu = false;
            List<string> sequencial = new List<string>(ordem);
            sequencial.Sort(new OrdemNatural());
            for (int i = 0; i < ordem.Count; i++)
                if (ordem[i] != sequencial[i]) mexeu = true;
            checar(mexeu, "modo aleatorio realmente embaralha");

            List<string> antiSequencia = new List<string>();
            for (int i = 0; i < 120; i++) antiSequencia.Add("foto-" + i + ".png");
            HashSet<string> ordensGeradas = new HashSet<string>(StringComparer.Ordinal);
            for (int tentativa = 0; tentativa < 16; tentativa++)
            {
                Embaralhar(antiSequencia, null);
                ordensGeradas.Add(string.Join("\n", antiSequencia.ToArray()));
            }
            checar(ordensGeradas.Count == 16,
                   "cada embaralhamento criptografico gera uma ordem independente");

            List<string> ordemComRecentes = new List<string>();
            List<string> historicoRecente = new List<string>();
            for (int i = 0; i < 20; i++) ordemComRecentes.Add("imagem-" + i);
            historicoRecente.AddRange(ordemComRecentes.GetRange(0, 5));
            AfastarRecentesDoInicio(ordemComRecentes, historicoRecente);
            bool afastouRecentes = true;
            for (int i = 0; i < 5; i++)
                afastouRecentes = afastouRecentes && !historicoRecente.Contains(ordemComRecentes[i]);
            checar(afastouRecentes,
                   "nova rodada afasta imagens vistas recentemente do inicio");

            List<string> rodadaAnteriorTeste = new List<string>();
            List<string> restantesTeste = new List<string>();
            for (int i = 0; i < 20; i++) rodadaAnteriorTeste.Add("foto-" + i);
            restantesTeste.AddRange(rodadaAnteriorTeste.GetRange(0, 19));
            PrepararNovaRodada(restantesTeste, "foto-19",
                rodadaAnteriorTeste, new List<string>());
            List<string> rodadaNovaTeste = new List<string>();
            rodadaNovaTeste.Add("foto-19");
            rodadaNovaTeste.AddRange(restantesTeste);
            checar(RodadaDiferente(rodadaNovaTeste, rodadaAnteriorTeste),
                   "nova rodada muda todas as posicoes e transicoes da anterior");

            // Uma rodada usa todas as imagens uma vez e sobrevive a uma nova
            // varredura (o equivalente a reiniciar o aplicativo).
            pos = 0;
            Dictionary<string, bool> rodada = new Dictionary<string, bool>(
                StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < total; i++)
            {
                string p = ArquivoAtual();
                if (p != null) rodada[p] = true;
                if (i + 1 < total) Trocar(+1);
            }
            checar(rodada.Count == total,
                   "modo aleatorio usa todas as imagens antes de repetir");
            checar(cfg.ExibidasNaRodada.Count == total,
                   "a rodada conta apenas imagens aplicadas com sucesso");
            string ultimaDaRodada = ArquivoAtual();
            Trocar(+1);
            checar(ArquivoAtual() != ultimaDaRodada,
                   "nova rodada nao repete imediatamente a ultima imagem");
            string atualSalvo = ArquivoAtual();
            cfg.Atual = atualSalvo;
            int exibidasSalvas = cfg.ExibidasNaRodada.Count;
            Varrer();
            HashSet<string> jaExibidas = new HashSet<string>(
                cfg.ExibidasNaRodada, StringComparer.OrdinalIgnoreCase);
            bool retomou = ArquivoAtual() == atualSalvo &&
                ordem.Count == 1 + total - exibidasSalvas;
            for (int i = 1; retomou && i < ordem.Count; i++)
                retomou = !jaExibidas.Contains(ordem[i]);
            checar(retomou,
                   "reabrir retoma apenas as imagens ainda nao exibidas na rodada");

            string identidadeA = Path.GetTempFileName();
            string identidadeB = Path.GetTempFileName();
            try
            {
                File.WriteAllText(identidadeA, "mesma imagem", Encoding.UTF8);
                File.Copy(identidadeA, identidadeB, true);
                Config memoriaImagem = new Config();
                PointF posicaoImagem = new PointF(0.25f, 0.75f);
                memoriaImagem.GuardarEnquadramento(identidadeA, posicaoImagem, 1.4f);
                float zoomImagem;
                PointF? recuperada = memoriaImagem.EnquadramentoDe(
                    identidadeB, out zoomImagem);
                checar(recuperada.HasValue && recuperada.Value == posicaoImagem &&
                       Math.Abs(zoomImagem - 1.4f) < 0.001f,
                       "posicao e zoom acompanham a identidade da imagem em outro caminho");
            }
            finally
            {
                try { File.Delete(identidadeA); } catch { }
                try { File.Delete(identidadeB); } catch { }
            }

            // Pausa para e retoma o relogio.
            cfg.Pausado = false; Atualizar();
            bool corria = relogio.Enabled;
            AlternarPausa();
            checar(corria && !relogio.Enabled, "Pausar para a troca automatica");
            AlternarPausa();
            checar(relogio.Enabled, "Retomar volta a trocar sozinho");
            checar(relogio.Interval == Math.Max(5, cfg.Intervalo) * 1000,
                   "o intervalo do relogio bate com o escolhido");

            // Abrir local da imagem: o arquivo atual existe mesmo.
            string atual = ArquivoAtual();
            checar(!string.IsNullOrEmpty(atual) && File.Exists(atual),
                   "o arquivo atual existe em disco (Abrir local funciona)");

            // Quantas imagens o menu de extensoes aceita.
            checar(Suportado("x.JPG") && Suportado("x.png") && !Suportado("x.txt"),
                   "filtro de extensao aceita imagem e recusa o resto");
            Config memoriaPastas = new Config();
            memoriaPastas.LembrarPasta(@"C:\Imagens\A");
            memoriaPastas.LembrarPasta(@"C:\Imagens\B");
            memoriaPastas.LembrarPasta(@"c:\imagens\a");
            checar(memoriaPastas.PastasRecentes.Count == 2 &&
                   memoriaPastas.PastasRecentes[0] == @"c:\imagens\a" &&
                   memoriaPastas.PastasRecentes[1] == @"C:\Imagens\B",
                   "memoria de pastas evita duplicatas e deixa a mais recente primeiro");
            checar(RotacaoExif(1) == RotateFlipType.RotateNoneFlipNone &&
                   RotacaoExif(6) == RotateFlipType.Rotate90FlipNone &&
                   RotacaoExif(8) == RotateFlipType.Rotate270FlipNone,
                   "orientacao EXIF vira a rotacao correta");
            checar(Ajuste.Centralizar == 0 && Ajuste.Esticar == 2 &&
                   Ajuste.Ajustar == 6 && Ajuste.Preencher == 10,
                   "os quatro ajustes usam exatamente os modos nativos do Windows");
            Rectangle centro = Enquadramento.Preencher(
                new Size(3732, 2524), new Size(1824, 982), new PointF(0.5f, 0.5f));
            Rectangle padrao = Enquadramento.Preencher(
                new Size(3732, 2524), new Size(1824, 982), null);
            Rectangle topo = Enquadramento.Preencher(
                new Size(3732, 2524), new Size(1824, 982), new PointF(0f, 0f));
            Rectangle fundo = Enquadramento.Preencher(
                new Size(3732, 2524), new Size(1824, 982), new PointF(1f, 1f));
            checar(padrao == centro && centro.Width == 1824 && centro.X == 0 && centro.Y < 0 &&
                   topo.Y == 0 && fundo.Bottom == 982,
                   "Preencher usa o mesmo centro inicial do editor e alcanca as bordas");
            Rectangle zoomMenor = Enquadramento.Manual(
                new Size(3732, 2524), new Size(1824, 982),
                new PointF(0.5f, 0.5f), 0.5f);
            checar(zoomMenor.Width <= centro.Width && zoomMenor.Height <= centro.Height &&
                   zoomMenor.Width <= 1824 && zoomMenor.Height <= 982,
                   "rodinha reduz o zoom ate mostrar a imagem inteira sem corta-la");
            checar(Config.TestarRecuperacao(),
                   "configuracao corrompida recupera inicio, ajustes e zoom da reserva");
            using (Bitmap fonteDpi = new Bitmap(12, 12))
            using (Bitmap copiaDpi = new Bitmap(12, 12))
            {
                fonteDpi.SetResolution(72f, 72f);
                copiaDpi.SetResolution(96f, 96f);
                using (Graphics g = Graphics.FromImage(fonteDpi)) g.Clear(Color.Blue);
                fonteDpi.SetPixel(11, 11, Color.Red);
                using (Graphics g = Graphics.FromImage(copiaDpi)) CopiarPixels(g, fonteDpi);
                checar(copiaDpi.GetPixel(11, 11).R > 200,
                       "a conversao copia pixels sem ampliar imagens de 72 DPI");
            }
            int trocaTeste = 0, reaplicarTeste = 0;
            bool primeiraTroca = ReservarTroca(ref trocaTeste, ref reaplicarTeste);
            bool segundaTroca = ReservarTroca(ref trocaTeste, ref reaplicarTeste);
            bool repetiuTroca = LiberarTroca(ref trocaTeste, ref reaplicarTeste);
            checar(primeiraTroca && !segundaTroca && repetiuTroca,
                   "o ultimo ajuste pedido durante uma troca nao e descartado");
            checar(linhaPrincipal != null,
                   "tarefas em segundo plano conseguem voltar para a interface");
            checar(Inicializacao.Comando(@"C:\Program Files\Kwall\Kwall.exe") ==
                   "\"C:\\Program Files\\Kwall\\Kwall.exe\"",
                   "inicializacao do Windows preserva caminhos com espacos");
            checar(Inicializacao.Aceitou(DialogResult.Yes) &&
                   !Inicializacao.Aceitou(DialogResult.No),
                   "a pergunta inicial respeita Sim e Nao");
            checar(MenuDesktop.Comando(@"C:\Program Files\Kwall\Kwall.exe") ==
                   "\"C:\\Program Files\\Kwall\\Kwall.exe\" --menu",
                   "menu do desktop chama o executavel mesmo com espacos no caminho");
            checar(DeveFecharMenu(true, true, false) &&
                   !DeveFecharMenu(false, true, false) &&
                   !DeveFecharMenu(true, true, true),
                   "menu fecha apenas depois de um novo clique fora dele");
            checar(ProgressoAleatorio(335, 244, false) == 245 &&
                   ProgressoAleatorio(335, 245, true) == 245,
                   "contador aleatorio usa o total real da pasta");

            r.AppendLine(falhas == 0
                ? "RESULTADO: todos os testes passaram."
                : "RESULTADO: " + falhas + " falha(s).");
            return r.ToString();
        }

        // ---------- icone ----------

        static Icon CriarIcone()
        {
            // O .ico embutido tem dez tamanhos; pedindo o tamanho de icone
            // pequeno do sistema, o Windows escolhe o certo para a bandeja
            // nesta escala de tela (16 px a 100%, 20 px a 125%) em vez de
            // espremer o de 256.
            try
            {
                using (Stream fluxo = System.Reflection.Assembly
                           .GetExecutingAssembly()
                           .GetManifestResourceStream("Kwall.icone"))
                {
                    if (fluxo != null)
                        return new Icon(fluxo, SystemInformation.SmallIconSize);
                }
            }
            catch { }
            return IconeDesenhado();
        }

        // Reserva, caso o recurso nao esteja no exe.
        static Icon IconeDesenhado()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (SolidBrush moldura = new SolidBrush(Color.FromArgb(240, 240, 248)))
                        g.FillRectangle(moldura, 2, 5, 28, 22);
                    using (SolidBrush ceu = new SolidBrush(Color.FromArgb(58, 104, 183)))
                        g.FillRectangle(ceu, 4, 7, 24, 18);
                    using (SolidBrush sol = new SolidBrush(Color.FromArgb(250, 220, 130)))
                        g.FillEllipse(sol, 20, 9, 6, 6);
                    using (SolidBrush morro = new SolidBrush(Color.FromArgb(28, 52, 92)))
                        g.FillPolygon(morro, new Point[] {
                            new Point(4, 25), new Point(13, 12), new Point(22, 25) });
                }
                IntPtr h = bmp.GetHicon();
                try
                {
                    using (Icon temporario = Icon.FromHandle(h))
                        return (Icon)temporario.Clone();
                }
                finally { Nativo.DestroyIcon(h); }
            }
        }
    }

    static class Programa
    {
        static bool saidaSolicitada;

        public static void SolicitarSaida() { saidaSolicitada = true; }

        static void PrepararRobustez()
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object remetente,
                ThreadExceptionEventArgs e)
            {
                Diagnostico.Registrar("interface", e.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object remetente,
                UnhandledExceptionEventArgs e)
            {
                Exception erro = e.ExceptionObject as Exception ??
                    new Exception(Convert.ToString(e.ExceptionObject));
                Diagnostico.Registrar("fatal", erro);
            };
            SynchronizationContext.SetSynchronizationContext(
                new WindowsFormsSynchronizationContext());
        }

        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            PrepararRobustez();

            if (args.Length > 0 && args[0] == "--autoteste")
            {
                string caminhoConfig = Config.Caminho();
                bool configExistia = File.Exists(caminhoConfig);
                byte[] configOriginal = configExistia
                    ? File.ReadAllBytes(caminhoConfig) : null;
                string relatorio;
                Bandeja bandejaTeste = null;
                try
                {
                    bandejaTeste = new Bandeja(true);
                    relatorio = bandejaTeste.Autoteste();
                }
                finally
                {
                    if (bandejaTeste != null) bandejaTeste.Liberar();
                    if (configExistia) File.WriteAllBytes(caminhoConfig, configOriginal);
                    else if (File.Exists(caminhoConfig)) File.Delete(caminhoConfig);
                }
                Nativo.AttachConsole(-1);
                Console.Write(relatorio);
                string saida = Path.Combine(
                    Path.GetDirectoryName(Application.ExecutablePath), "autoteste.txt");
                try { File.WriteAllText(saida, relatorio, Encoding.UTF8); }
                catch { }
                return relatorio.Contains("FALHA") ? 2 : 0;
            }

            bool abrirMenu = args.Length > 0 && args[0] == "--menu";
            if (abrirMenu && ControleRemoto.PedirMenu()) return 0;

            Config inicio = Config.Carregar();
            if (!inicio.InicioWindowsDefinido)
            {
                DialogResult resposta = MessageBox.Show(
                    "Deseja que o Kwall inicie automaticamente junto com o Windows?",
                    "Kwall — inicialização automática",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2);
                inicio.InicioWindowsDefinido = true;
                inicio.IniciarWindows = Inicializacao.Aceitou(resposta);
                inicio.Salvar();
            }
            Inicializacao.Definir(inicio.IniciarWindows);
            MenuDesktop.Registrar();

            bool primeira;
            bool primeiraLegada;
            using (Mutex travaLegada = new Mutex(true, "KaelithWall_instancia_unica", out primeiraLegada))
            using (Mutex trava = new Mutex(true, "Kwall_instancia_unica", out primeira))
            {
                if (!primeira || !primeiraLegada)
                {
                    if (abrirMenu)
                    {
                        Thread.Sleep(250);
                        ControleRemoto.PedirMenu();
                    }
                    return 0;
                }
                while (!saidaSolicitada)
                {
                    Bandeja bandeja = null;
                    try
                    {
                        bandeja = new Bandeja(false, abrirMenu);
                        abrirMenu = false;
                        Application.Run(bandeja);
                        if (!saidaSolicitada)
                        {
                            Diagnostico.Registrar("ciclo",
                                new InvalidOperationException(
                                    "O ciclo da bandeja terminou sem solicitacao de saida."));
                            Thread.Sleep(1000);
                        }
                    }
                    catch (Exception e)
                    {
                        Diagnostico.Registrar("ciclo", e);
                        Thread.Sleep(1000);
                    }
                    finally
                    {
                        if (bandeja != null) bandeja.Liberar();
                    }
                }
            }
            return 0;
        }
    }
}
