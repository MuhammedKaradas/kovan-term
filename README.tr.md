<p align="center"><img src="docs/images/logo.png" alt="" width="96"></p>

<h1 align="center">Kovan Term</h1>

<p align="center"><a href="README.md">English</a> · <b>Türkçe</b></p>

AI kodlama ajanlarını (Claude Code, Codex, Antigravity…) **sonsuz bir tuval** üzerinde, her biri
kendi **gerçek terminalinde**, yan yana çalıştıran hafif bir Windows uygulaması.

> ⚠️ Henüz başında: 0.1.0 ilk sürüm, pürüzler olabilir. Sırada ne var: [docs/roadmap.md](docs/roadmap.md) (İngilizce)

![Tuvalde dört ajan: iki Claude Code, OpenCode ve Codex](docs/images/canvas.png)

<sub>İki Claude Code ajanı, OpenCode ve Codex küçük bir proje üzerinde çalışıyor. Dördü de onayını bekliyor: Allow ve Deny düğmeleri hem başlık çubuklarında hem Ajanlar panelinde.</sub>

## Neden?

Birden fazla ajanı terminal sekmeleri arasında yönetmek zor. Electron tabanlı tuval uygulamaları
(OpenCove, TermCanvas) bu sorunu çözüyor ama ağır. Kovan Term aynı fikri yerel .NET/WPF ve Windows
Terminal'in GPU hızlandırmalı terminal bileşeniyle, düşük kaynak tüketimiyle hedefliyor: 4 terminal
~190 MB RAM kullanıyor, WebView2 içinde xterm.js kullanan bir karşılığından ~3,5 kat az
([ölçüm](docs/decisions/0002-terminal-dependency-risk.md)).

## Özellikler

- Kaydırılıp yakınlaştırılabilen sonsuz tuval
- Tuval üzerinde sürüklenip boyutlandırılabilen gerçek terminaller
- Profiller: PowerShell, cmd, Claude Code (DeepSeek ya da yerel Ollama ile de), Codex, Antigravity, Cursor CLI, OpenCode, Qwen Code, GitHub Copilot CLI, Gemini CLI + kendi profillerin ([docs/profiles.md](docs/profiles.md))
- SSH ile başka makineler: derleme sunucusunda ya da bulut makinesinde kabuk, Claude Code ve Codex; oradaki tmux oturumunda çalışır, bağlantı kopsa da Kovan kapansa da sürer ([docs/profiles.md](docs/profiles.md#machines-reached-over-ssh))
- Çalışma dizini seçimi, tuvalde sağ tıkla "Burada yeni terminal"
- Tek bir istemi birden çok ajana aynı anda gönder; ör. aynı görevde Claude Code, Codex ve Antigravity'yi karşılaştır
- Ajanlar odağını almadan yanlarında yardımcı bir terminal açabilir (geliştirme sunucusu, test), diğer terminalleri okuyabilir ve bir çıktıyı ya da başka bir ajanı bekleyebilir ([docs/agent-node-tools.md](docs/agent-node-tools.md))
- Başka bir uygulamadayken bir ajan seni beklediğinde ya da işini bitirdiğinde Windows bildirimi; tıklayınca ona gider
- İstersen başka yerde (VS Code, Windows Terminal) başlattığın Claude Code oturumları da Ajanlar panelinde; biri seni beklediğinde bildirim ([docs/outside-sessions.md](docs/outside-sessions.md))
- Dosyaları ya da ekran görüntülerini terminale sürükle, yolları ajana yazılsın
- Ana ekran: tüm çalışma alanlarında seni bekleyenler ve çalışanlar, bugünün ve bu haftanın işi, plan limitleri, PR'lar ve açık görevler tek ekranda (`Ctrl+Shift+J`)
- Araçlar: Claude Code ve Codex'te kurulu MCP sunucuları, plugin'ler, skill'ler, alt ajanlar, komutlar ve hook'lar tek pencerede (`Ctrl+Shift+U`)
- İstatistikler: Claude Code ve Codex oturumlarından gün, proje ve modele göre süre ve token
- Sekmeler halinde birden çok çalışma alanı (ör. proje başına bir tane); gizli olanlardaki ajanlar çalışmayı sürdürür, seni beklediklerinde sekmede görünür
- Çalışma alanı otomatik kaydedilir ve açılışta geri gelir
- Dikte: konuşarak terminale yaz; ses bilgisayarında Whisper ile yazıya çevrilir (`Ctrl+Shift+Space`)
- Türkçe ve İngilizce sesli komutlar: "bekleyen ajana git", "Claude'a söyle testleri çalıştır" (`Ctrl+Shift+K`)
- Terminalde arama (`Ctrl+Shift+H`) ve geçmişi temizleme (`Ctrl+Shift+L`)
- Klavye kısayolları: terminaller arası geçiş, tümünü sığdır, yakınlaş ([docs/shortcuts.md](docs/shortcuts.md))
- "Fotoğraf modu" ile akıcı kaydırma ve zoom; ekran dışındaki terminaller uyur
- Windows 11 görünümü (Mica, Fluent kontroller); açık, koyu ya da Windows'a uyan tema; Dracula, Nord, Tokyo Night, Catppuccin gibi terminal renk şemaları

## Ekran görüntüleri

| | |
|---|---|
| ![Değişiklikler paneli](docs/images/changes.png) | ![Pano](docs/images/board.png) |
| **Değişiklikler**: seçili projede ajanların değiştirdikleri, fark (diff) olarak | **Pano**: ajanlara görevler; görevi kendileri alıp bitince tamamlandı olarak işaretliyorlar |
| ![İstatistik penceresi](docs/images/statistics.png) | ![Açık tema](docs/images/light.png) |
| **İstatistikler**: güne, projeye ve modele göre süre, token ve commit | Açık tema |

## Gereksinimler

- Windows 10 1903+ / Windows 11
- Kullanmak istediğin ajanların CLI'ları (ör. `claude`) `PATH`'te olmalı

## Kurulum

[Releases](https://github.com/MuhammedKaradas/kovan-term/releases) sayfasından
`KovanTerm-<sürüm>-win-x64.zip` dosyasını indir, bir klasöre aç ve `KovanTerm.exe`'yi çalıştır.
.NET kurulumu gerekmez. Exe henüz imzalı olmadığı için SmartScreen uyarısı çıkarsa
"Ek bilgi → Yine de çalıştır".

[.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) kuruluysa
`KovanTerm-<sürüm>-win-x64-small.zip` (~62 MB yerine ~6 MB) aynı şekilde çalışır.

Kovan açılırken GitHub'a daha yeni bir sürüm olup olmadığını sorar, varsa bir düğme gösterir; senin yerine hiçbir
şey indirmez ya da kurmaz. Ayarlar → About bölümünden kapatılabilir. Aynı yerden, sürümler arasında güncellenen ajan
durum kurallarını almayı da açabilirsin (varsayılan kapalı): bu repodan bir veri dosyası, kod değil
([docs/screen-rules.md](docs/screen-rules.md#updates-between-releases)).

Sürüm derlemeleri bir kez de çökme raporu ve kullanım istatistiği gönderilip gönderilmeyeceğini sorar; sen
onaylamadıkça ikisi de kapalıdır. Çökme raporunda yalnızca hata ve sürüm bilgileri vardır, yollar ve adlar silinir
(tüm alanlar [docs/crash-reports.md](docs/crash-reports.md)'de). Kullanım istatistiği ise sabit bir olay listesinden
günlük sayılardır, ör. "bir Codex düğümü açıldı" (hepsi [docs/usage-stats.md](docs/usage-stats.md)'de). Belgeler İngilizce.

## Kaynaktan çalıştırma

[.NET 10 SDK](https://dotnet.microsoft.com/download) gerekir.

```bash
git clone https://github.com/MuhammedKaradas/kovan-term.git
cd kovan-term
dotnet run --project src/KovanTerm -c Release
```

## Belgeler (İngilizce)

- [Mimari](docs/architecture.md)
- [Profiller](docs/profiles.md)
- [Klavye kısayolları](docs/shortcuts.md)
- [Yol haritası](docs/roadmap.md)
- [Mimari karar kayıtları](docs/decisions/)
- [Katkı kuralları](CONTRIBUTING.md): derleme, test ve değişiklik gönderme
- [Davranış kuralları](CODE_OF_CONDUCT.md)
- [Güvenlik politikası](SECURITY.md): açıkları gizli bildirin
- [Gizlilik](docs/privacy.md): Kovan'ın yaptığı tüm bağlantılar ve nasıl kapatılacakları

## Teşekkürler

Kovan Term, tuval tabanlı ajan uygulamalarının hafif ve Windows'a özgü bir yorumu olarak başladı. Büyüdükçe
Onur Özcan'ın ([onurozcan](https://github.com/onurozcan)) **[omux](https://github.com/onurozcan/omux)**'undan çok şey öğrendi:
Claude Code ve Codex oturumlarını yan yana, her birini kendi dalında çalıştıran yerel bir macOS uygulaması (SwiftUI).
Açık kaynak olarak geliştirdiği için teşekkürler.

Mac'te doğrudan omux'u kullanabilirsiniz. Linux'ta İsmail Oktay Dak'ın ([radioheavy](https://github.com/radioheavy))
[omux for Linux](https://github.com/radioheavy/omux-linux)'u aynı uygulamayı oraya taşıyor (GTK 4, Rust). Kovan Term
bir port değil: Windows için kendi tuvali olan, omux'tan öğrenmiş ayrı bir uygulama.

Kovan Term'in birçok özelliği omux'un izinden gidiyor, bunlardan bazıları:
- Codex'in durumunu OSC 7501 bildirimlerinden okumak ve izin sorularını terminalin dışından cevaplamak;
- ajana not gönderilebilen Changes paneli;
- worktree'nin PR durumu ve kırık kontrollerin ajana gönderilmesi;
- bildirimler, durum ışığı ve bilgisayarı uyanık tutmak;
- terminallere konuşmalarının adını vermek ve terminale dosya bırakmak;
- süre ve token istatistikleri.

Kod Kovan Term'in kendisinin (C#/WPF), ama bunlardan birçoğunun nasıl çalıştığı omux'un kaynağından (MIT)
öğrenildi.

Kendi yolundan gittiği yerler:
- notlar, gruplar, web önizlemeleri ve çalışma alanları olan sonsuz bir tuval;
- dikte ve sesli komutlar;
- mesajlar, görev panosu ve dosya kilitleriyle, ajanların terminal açıp okuyabildiği ve bekleyebildiği bir ajan ağı;
- WSL içindeki ajanlar;
- tek istemi birden çok ajana göndermek.

## Kod imzalama politikası

Kovan Term'in sürüm dosyaları bu repodan, GitHub Actions'taki [Release iş akışıyla](.github/workflows/release.yml)
derlenir. Dosyaların [SignPath Foundation](https://signpath.org) üzerinden imzalanması kuruluyor; o zamana kadar
sürümler (0.1.0 dahil) imzasızdır, indirdiğiniz dosyayı her sürümdeki `.sha256` dosyalarıyla doğrulayabilirsiniz.

- Commit yetkisi ve inceleme: [MuhammedKaradas](https://github.com/MuhammedKaradas)
- İmza onayı: [MuhammedKaradas](https://github.com/MuhammedKaradas)
- Gizlilik: [docs/privacy.md](docs/privacy.md) (İngilizce). Kovan, orada listelenenler dışında kullanıcı istemedikçe
  başka sistemlere bilgi göndermez; listelenenlerin her biri kapatılabilir.
## Lisans

[MIT](LICENSE)
