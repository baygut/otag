# Otag'ı Windows'ta deneme rehberi

Teşekkürler! Bu, Otag'ın Windows sürümünün ilk denemesi. **Uygulama bir Mac'te yazıldı. GitHub'daki
bir Windows makinesinde açıldı ve pencereleri göründü, ama henüz kimse gerçek bir bilgisayarda konuşarak kullanmadı.** Yani
bir şeylerin bozuk çıkması normal; aradığımız da tam olarak bu.

Otag sesle çalışan bir yardımcı: konuşursun, o tıklar, yazar, kaydırır, çizer. Uzun işleri arka planda yapar.

## 1. Önce bunları kur

1. **Windows 11** (64 bit). Windows 10'da da açılabilir ama konuşma tanıma için Windows 11 öneriliyor.
2. **Microsoft Visual C++ çalışma dosyaları (x64)**. Konuşma tanıma bununla çalışır. Çoğu bilgisayarda zaten vardır;
   yoksa Otag söyler ve Microsoft'un sayfasını açar.
3. Claude ya da ChatGPT aboneliğin. İkisinden biri yeter:

   **Claude ile** (önerilen): PowerShell'i aç, sırayla yaz:

   ```powershell
   irm https://claude.ai/install.ps1 | iex
   claude auth login
   ```

   **ChatGPT ile**:

   ```powershell
   powershell -ExecutionPolicy ByPass -c "irm https://chatgpt.com/codex/install.ps1 | iex"
   codex login
   ```

   Tarayıcı açılır, hesabınla giriş yaparsın. Otag giriş bilgilerini görmez.

## 2. Başlat

1. Zip dosyasını bir klasöre çıkar (Masaüstü olur). Zip'in içinden çalıştırma.
2. `Otag.exe` dosyasına çift tıkla.
3. **SmartScreen uyarısı** çıkar: "Windows kişisel bilgisayarınızı korudu". Uygulama imzalı olmadığı için bu normal.
   *Ek bilgi*, sonra *Yine de çalıştır*. Dosyanın sana güvendiğin birinden geldiğinden emin değilsen çalıştırma.
4. Ekranın üst ortasında turuncu bir küre ve bir hazırlık penceresi açılır. Hazırlık penceresi eksikleri söyler ve
   konuşma modelini indirir: *Hızlı* 190 MB, *Doğru* 574 MB. İnerken yazarak kullanabilirsin (**Ctrl+Alt+Space**).
5. **İzinler**: Windows mikrofonu ilk kullanımda, kamerayı ilk "şuna bak" dediğinde sorabilir. Sormadan çalışmıyorsa:
   Ayarlar > Gizlilik ve güvenlik > Mikrofon (ve Kamera) > *Masaüstü uygulamalarının erişmesine izin ver*.

Çıkmak için: saatin yanındaki tilki simgesine sağ tıkla, *Otag'dan çık*.

**Bilmen gerekenler.** Sesin bilgisayarından çıkmaz. Ama duyduklarının yazısı ve öndeki pencerenin içeriği Claude'a ya da
ChatGPT'ye gider. Toplantıdayken küreye tıklayıp sustur. Otag ekranda yaptıklarını önceden sormaz; denerken önemli bir
pencereyi açık bırakma.

## 3. Deneme listesi

Her satırı dene, yanına OK ya da ne olduğunu yaz. Olmazsa bir kez daha dene, sonra devam et.

### Küre ve cevaplar

| Yap ya da söyle | Olması gereken |
|---|---|
| Bir şey söylemeden bak | Küre yavaşça süzülür |
| Konuş | Kürenin içinde sesinle oynayan beş ışık açılır |
| Küreye tıkla | "Dinlemiyorum" der, küre söner. Görev çubuğundaki mikrofon simgesi kaybolur |
| Yeniden tıkla | "Dinliyorum" der |
| Küreyi basılı tut ve sürükle | Kalkar, damla gibi uzar; köşeler ve kenar ortaları hafifçe çeker |
| Küreyi alt kenara bırak, "nasılsın" de | Cevap kürenin üstünde açılır |
| Cevap açıkken cevabın üstünden arkadaki pencereye tıkla | Tık arkadaki uygulamaya geçer |
| Ctrl+Alt+Space, "merhaba" yaz, Enter | Cevap verir, klavye önceki uygulamaya döner |

### Ekranda iş yapma

| Yap ya da söyle | Olması gereken |
|---|---|
| "Not Defteri'ni aç" | Açılır |
| "Şunu yaz: yarın saat onda toplantı var" | Not Defteri'ne yazar |
| "Hepsini seç ve sil" | Metin gider |
| "Chrome'u aç" (ya da Edge), "yeni sekme aç" | Açılır, yeni sekme gelir |
| "wikipedia'yı aç ve İstanbul'u ara" | Sayfa açılır, arama yapılır |
| Fareyi bir bağlantının üstüne koy, "bunu aç" | O bağlantıyı açar |
| Fareyi bir düğmenin üstüne koy, "mouse'uma bak, bu ne" | Düğmeyi anlatır, kamera açılmaz |
| "Chrome'u sola yasla", "Not Defteri'ni sağa yasla" | Pencereler yan yana durur |
| "Bu pencereyi büyüt", "eski haline getir", "küçült" | Söylediğin olur |
| "Yeni masaüstü aç", sonra "masaüstü 1'e geç" | Masaüstü değişir |
| Masaüstünde bir dosya varken: "şu dosyayı şu klasöre sürükle" | Dosya taşınır |
| Bir video açıkken "videoyu durdur", "videoyu oynat" | Durur, devam eder |

### Kaydırma

| Yap ya da söyle | Olması gereken |
|---|---|
| Uzun bir sayfada "aşağı kaydır" | Sayfa akmaya başlar |
| "daha hızlı", "yavaş", "yukarı" | Hız ve yön değişir |
| "dur" | Durur |
| Akarken fare tekerleğini çevir | Hemen durur |
| Sonuna kadar bırak | Durur ve "Sayfanın ucuna geldim" der |

### Çizim ve gösterme

| Yap ya da söyle | Olması gereken |
|---|---|
| "Yeni sekme düğmesi nerede, göster" | Düğmeyi elle çizilmiş gibi işaretler |
| "Ekrana yılbaşı ağacı çiz" | Çizgi çizgi bir ağaç çizer, tıklar altındaki uygulamaya geçer |
| "Bu çizimi kaydet" | Penceredeki Kaydedilenler'de görünür |
| "Çizimi dosya olarak kaydet" | İndirilenler klasörüne PNG gelir |
| Bir sohbet kutusu öndeyken "çizimi buraya ekle" | Resim kutuya yapışır, **göndermeden** kalır |
| Escape'e bas | Çizim silinir |

### Kartlar

| Yap ya da söyle | Olması gereken |
|---|---|
| "Alışveriş listesi yap: süt, ekmek, yumurta" | İşaretlenebilen bir liste |
| "Bana kısa bir teşekkür yazısı hazırla" | Düzenlenip kopyalanabilen bir metin |
| "Çay ile kahveyi tabloyla karşılaştır" | Tablo |
| "Bana üç film öner, ben seçeyim" | Seçenekler; tıklayınca seçilir |
| "Bir dakikalık sayaç başlat" | Geri sayar, bitince ses çıkar |

### Kamera

| Yap ya da söyle | Olması gereken |
|---|---|
| Eline yazılı bir kâğıt al, "şuna bir bak" | Kamera açılır, kendisi bakar, okur, kapanır |
| Kâğıdı uzakta tut, "şuna bak" | "Biraz yaklaştır" gibi bir ipucu verir, yeniden bakar |
| Kamera açıkken çarpıya bas | Kapanır, kamera ışığı söner |

### Arka plandaki görevler

| Yap ya da söyle | Olması gereken |
|---|---|
| "Arka planda bu haftaki hava durumunu araştır" | Görev kartı çıkar, sen işine devam edersin, sonuç gelir |
| "Yarın İstanbul'da yağmur var mı" | "Bakıyorum" der, az sonra kısa cevap verir, görev listesinde görünmez |
| Mail bağlıysa: "kendime 'deneme' yazan bir mail at" | **Göndermeden önce** kürenin altında onay sorar |
| Onay çıkınca sadece "evet" de | Göndermez, tam cevap ister |
| "gönderme" de | Göndermez |
| Yeniden dene, "evet gönder" de ya da düğmeye bas | Gönderir |

### Hafıza ve pencere

| Yap ya da söyle | Olması gereken |
|---|---|
| "Ana kanal dediğim Teams'teki Genel kanalı, bunu unutma" | Penceredeki Bildiklerim'de görünür |
| "Ana kanalı unut" | Oradan silinir |
| "Bunu kaydedelim" (bir cevaptan sonra) | Kaydedilenler'e girer |
| "Otag'ı aç" | Pencere açılır: Akış, Görevler, Kaydedilenler, Bildiklerim, Servisler, Ayarlar |
| Ayarlar'da küre boyutunu, dili ve modeli değiştir | Hemen uygulanır |
| Ayarlar'da Claude ve ChatGPT arasında geç (ikisi de kuruluysa) | Diğeriyle devam eder |
| Otag'ı kapatıp aç, "nerede kalmıştık" | Son konuşmayı hatırlar |

### Duyma

| Yap ya da söyle | Olması gereken |
|---|---|
| "Merge request'e comment ekle, pipeline fail olmuş" (söyledikten sonra Akış'a bak) | İngilizce sözler doğru yazılmış |
| Hoparlörden video çalarken konuş | Seni duyar, videonun sözlerini komut sanmaz |
| Dinlerken müzik aç | Müziğin sesi kısılmamalı. Kısılıyorsa Ayarlar > Duyma'daki nota bak ve bize yaz |
| Kulaklığı tak, çıkar | Dinlemeye devam eder |

**ChatGPT ile deniyorsan** bunlar hata değil, bilinen eksikler: Claude'daki bağlantılar (Gmail, Takvim gibi) yoktur;
Windows'ta her komut ve her dosya değişikliği için ayrı ayrı onay ister; internet gereken bir komutta sormak yerine
vazgeçebilir.

## 4. Sorun olursa: kayıt dosyası

Kayıt şurada (Win+R'ye yapıştır): `%LOCALAPPDATA%\Otag\Logs`

- `otag.log`: şu anki oturum. `otag-previous.log`: bir önceki. Uygulama çöktüyse yeniden açınca lazım olan budur.
- **Dikkat: bu dosyalarda Otag'ın duyduğu her söz, verdiği cevaplar, pencerelerin ve düğmelerin adları yazar.** Yanında
  konuşan başkaları da dahil. Göndermeden önce aç, bak, istemediğin yerleri sil. Sadece güvendiğin kişiye, doğrudan gönder.

Yanına şunları da yaz: Windows sürümün, işlemci ve ekran kartın, hangi konuşma modelini indirdiğin, ne dediğin, ne
beklediğin, ne olduğu ve saat kaçta olduğu. Ekran görüntüsü çok yardımcı olur.

Otag hiç açılmıyorsa ya da pencereler tuhaf görünüyorsa: Otag klasöründe boş bir yere Shift basılıyken sağ tıkla,
*PowerShell penceresini burada aç* (ya da *Terminal'de aç*) de ve şunu yaz:

```powershell
.\Otag.exe --self-check kontrol
```

Yarım dakika kadar sonra `kontrol` klasöründe pencerelerin örnek resimleri ve `result.txt` olur. O klasörü gönder. İçinde
yalnızca örnekler, Windows sürümün ve o an öndeki uygulamanın adı vardır.

## 5. Kaldırma

Otag'dan çık, klasörünü sil, `%LOCALAPPDATA%\Otag` klasörünü sil. Başka bir yere bir şey kurmaz.
