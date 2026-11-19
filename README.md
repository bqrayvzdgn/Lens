# Lens

Türkçe desteği olmayan oyunlar için **motordan bağımsız, tamamen yerel** Türkçe alt yazı. Lens oyuna hiçbir şey enjekte etmez: oyunun alt yazısını ekranda kendisi bulup okur (Windows OCR), bilgisayarında çalışan bir çeviri modeliyle Türkçeye çevirir ve çeviriyi orijinal metnin üstüne yerleştirir. İnternet, hesap veya API anahtarı gerekmez. Unity, Unreal, özel motor ya da anti-cheat'li olması fark etmez.

## Gereksinimler

- Windows 10 2004 veya sonrası (Windows 11 önerilir)
- .NET 10 SDK (derlemek için)
- Windows'ta **İngilizce OCR dil paketi** (İngilizce dil ekliyse zaten vardır)
- Oyun **kenarlıksız pencere (borderless windowed)** modunda olmalı. Exclusive fullscreen'de overlay görünmez.
- Çeviri modeli için ~870 MB disk ve çalışırken ~1,3 GB RAM

## Kurulum (bir kez)

Çeviri modelini indir (Helsinki-NLP `opus-mt-tc-big-en-tr`, CC-BY-4.0, onnx-community ONNX int8 sürümü). Script sabit bir revizyondan indirir, ONNX dosyalarını SHA256 ile doğrular:

```bash
powershell -ExecutionPolicy Bypass -File scripts/download-model.ps1
```

## Çalıştırma

```bash
dotnet run -c Release --project src/Lens.App
```

Lens sistem tepsisinde çalışır (sarı "L" simgesi).

1. Oyunu kenarlıksız pencere modunda aç ve oyunun ayarlarından alt yazıları aç.
2. Oyun öndeyken bir kez **Ctrl+Shift+F9**'a bas. Hiçbir şey çizmen gerekmez: Lens o oyunu hatırlar ve alt yazıyı kendisi bulur.
3. Sonraki açılışlarda hiçbir şeye basmana gerek yok. Aynı kısayol o oyunda Lens'i kapatır.

| Kısayol | İşlev |
| --- | --- |
| Ctrl+Shift+F9 | Öndeki oyunda Lens'i aç/kapat |
| Ctrl+Shift+F10 | Türkçe alt yazıyı göster/gizle (İngilizceyi görmek için) |
| Ctrl+Shift+F11 | Duraklat / devam et |

Ctrl+Alt kombinasyonları bilerek kullanılmıyor: Türkçe Q klavyede Ctrl+Alt, AltGr ile aynıdır (AltGr+T = ₺).

## Dosyalar

Hepsi `%APPDATA%\Lens` altında (tepsi menüsü > "Ayar klasörünü aç"):

| Yol | İçerik |
| --- | --- |
| `settings.json` | Ayarlar. İlk açılışta varsayılanlarla oluşturulur; başlangıçta doğrulanır. |
| `profiles\<oyun>.json` | Lens'in açık olduğu oyun ve öğrendiği alt yazı bandı |
| `cache\<oyun>.json` | Çeviri önbelleği. Aynı cümle bir daha çevrilmez. |
| `models\opus-mt-tc-big-en-tr\` | Yerel çeviri modeli |
| `logs\lens-YYYYMMDD.log` | Olay kaydı (`tick outcome=Translated chars=48` gibi) |

## Nasıl çalışır

```
her 100 ms: oyun önde mi? -> alt yazı bölgesini yakala -> pikseller değişti mi? (ucuz ön filtre)
  -> OCR -> gösterilen satırla aynı mı? (OCR kayması toleranslı) -> metin oturdu mu? (TextStabilizer)
  -> önbellek / yerel çeviri modeli -> alt yazıyı göster
```

- **Alt yazıyı otomatik bulma:** Lens önce oyun penceresinin alt-orta kısmını tarar (yüksekliğin %60–97'si, genişliğin ortadaki %80'i; köşelerdeki harita ve hız göstergesi dışarıda kalır). Diyalog filtresinden geçen ilk iki satırın yüksekliğini öğrenip taramayı o banda daraltır ve bandı oyun profiline kaydeder. Bantta 2 dakika boyunca diyalog görülmezse geniş taramaya döner. Pencere taşınsa ya da çözünürlük değişse de çalışır, çünkü bölge her seferinde pencereye göre yeniden hesaplanır.
- Overlay, `WDA_EXCLUDEFROMCAPTURE` ile ekran yakalamasından dışlanır. Böylece Lens altındaki oyun metnini görmeye devam eder ve kendi alt yazısını okumaz.
- Türkçe alt yazı orijinal metnin tam yerine, onu örten ve yalnızca metin kadar olan bir kutuda, orijinalle aynı yazı boyutunda gösterilir. İngilizceyi görmek için Ctrl+Shift+F10.
- Bölgedeki her yazı çevrilmez: tek kelimelik ya da çoğu büyük harf olan satırlar (plaka, HUD, menü) atlanır, "AD: ..." biçimindeki konuşma satırları tutulur.
- Cümle gibi bitmeyen (. ! ? … ile bitmeyen ve "AD:" ile başlamayan) metin ve İngilizce olmayan harf içeren OCR okumaları çevrilmez; böylece garaj menüsü gibi yazılar ve bozuk okumalar ayıklanır. Alt yazılarında noktalama olmayan bir oyunda `settings.json` > `RequireSentenceEnd` değerini `false` yap.
- Yatayda ortada olmayan satırlar da atlanır (menü ipuçları, yan paneller). Alt yazıları sola dayalı bir oyunda `settings.json` > `SubtitleCenterTolerance` değerini `0.5` yap (kontrol kapanır).
- Yeni İngilizce metin belirince eski Türkçe alt yazı soluklaşır, yeni çeviri gelince yerini alır.
- Kısa replikler için Türkçe metin, İngilizce kaybolsa bile okunacak kadar kalır: 1,2 sn + karakter başına 50 ms (en fazla 5 sn). Yeni replik gelince hemen yerini alır.
- Diyalog kapanınca (art arda iki boş okumadan sonra) alt yazı kaybolur. Oyundan alt-tab ile çıkınca gizlenir, geri dönünce yeniden görünür.

## Bilinen sınırlamalar

- Çeviri kalitesi bulut servislerinden (DeepL vb.) düşüktür; anlam genelde doğrudur ama argo ve deyimlerde takılabilir.
- Overlay, ekran yakalamasından dışlandığı için **OBS/Discord kayıtlarında da görünmez**.
- OCR süslü fontlarda, şeffaf ya da hareketli arka planlarda hata yapabilir.
- Bazı flip-model/HDR oyunlarda GDI yakalaması siyah kare verebilir (henüz gerçek oyunda doğrulanmadı).
- Kaynak dil şimdilik İngilizce.

## Performans

Ryzen 5 5500 üzerinde, oyun (NFS Heat) arka planda açıkken, 8 gerçek replikle ölçüldü (2026-11-18):

| Çeviri ayarı | Ortalama çeviri | Satır başına işlemci süresi |
| --- | --- | --- |
| 6 thread, spinning açık (eski varsayılan) | 212–219 ms | ~2100 ms |
| 6 thread, spinning kapalı | 138 ms | ~400 ms |
| **2 thread, spinning kapalı (varsayılan)** | **139 ms** | **~195 ms** |
| 1 thread, spinning kapalı | 175 ms | ~154 ms |

Oyun içi bir oturumda (25 satır) ilk okumadan Türkçe metnin görünmesine kadar ortanca 757 ms ölçüldü: ~260 ms alt yazının soluklaşarak belirmesi, ~100 ms doğrulama, ~390 ms çeviri (eski ayarlarla). Model açılışta ~4–5 sn'de yüklenir, çalışırken ~1,4 GB RAM kullanır; önbellekteki satırlar anında gelir.

- `TranslatorThreads` (varsayılan 2) ve `TranslatorSpinning` (varsayılan kapalı): yukarıdaki ölçüme göre seçildi.
- Tarama aralığı duruma göre değişir: satır otururken `SettlingIntervalMs` (50), diyalog sırasında `CaptureIntervalMs` (100), birkaç saniyedir diyalog yoksa `IdleIntervalMs` (250), oyun önde değilken 500 ms.
- Önbellek anahtarları boşluk ve tırnak/tire/üç nokta farklarını yok sayar; OCR aynı satırı "Aw, I dunno..." ve "Aw, Idunno..." diye okusa da tek kayıt kullanılır.
- Log'daki `tick` satırları her aşamanın süresini yazar: `ocrMs`, `translateMs` ve `latencyMs` (yazı ilk okunduğundan Türkçe görünene kadar).

Decoder kurgusu ölçümle seçildi: ilk adımda merged decoder'ın cache'siz dalı, sonraki adımlarda ayrı `decoder_with_past` modeli. Merged decoder'ın cache dalı bu makinede adım başına ~85 ms ile 3 kat daha yavaştı.

## Geliştirme

```bash
dotnet build Lens.slnx
```

```bash
dotnet test
```

- `src/Lens.Core`: saf mantık (değişiklik tespiti, kararlılık, metin, çeviri, önbellek, boru hattı). Windows'a bağlı değil, tamamen test edilebilir.
- `src/Lens.Translation.Onnx`: yerel çeviri (ONNX Runtime + SentencePiece tokenizer).
- `src/Lens.App`: WPF uygulaması (GDI yakalama, Windows OCR, overlay, kısayollar, tepsi).
- `tests/Lens.Core.Tests`: xUnit.
- Kodlama standartları kapsamı: `.dev-standards.json` (`cli-worker` profili).
