# PC-Pulse / Diviia Monitör

Kurulum sürümü: Diviia_Monitor_Setup_x64.exe dosyasını açıp kurulumu tamamlayın. Diviia Monitör kısayoluyla başlatın.

Taşınabilir sürüm için ZIP dosyasının tamamını bir klasöre çıkarıp `RiseMonitor.exe` dosyasını açın. Uygulamayı ZIP içinden çalıştırmayın. Gerekli dosyaları aynı klasörde tutun.

Yayımlanan paketleri [Releases](https://github.com/leyjonix-art/PC-Pulse/releases) bölümünde bulabilirsiniz. Kaynak koddan derlemek için [İngilizce README](README.md) dosyasındaki derleme adımlarını izleyin.

Windows yönetici erişimi isteğini kabul edin. Telefon/tableti PC ile aynı ağa bağlayıp QR'ı okutun. Gerekli sensör sürücüsü ve Özel ağ bağlantısı arka planda hazırlanır. Büyük QR kodunu okutun veya Tarayıcıda aç düğmesini kullanın. Üstteki çizgi pencereyi alta alır; çarpı uygulamayı ve sensör okuyucusunu kapatır. Alta alındığında ölçümler sürer, animasyon durur.

Ana ekranda CPU/GPU/RAM ve güç kadranları, gerçek kullanım geçmişi, sistem bilgileri ve sıcaklıklar bulunur. Grafik açılıştan itibaren dolar. Daha fazla, ilgili donanımın ayrıntılarını açar. Üstteki Donanım ve depolama düğmesi bütün donanımları ve diskleri birlikte gösterir. Göstergelere dön düğmesi ana ekrana döndürür. Mobilde aynı kontrol çip simgesiyle görünür; sol menü yoktur.

Altı tema: Zümrüt, Mor, Kızıl, Beyaz, Siyan ve Altın. Temalar bilgisayarda üst çubukta sıralanır; telefonda renkli yuvarlağa basarak tema menüsünü açabilirsiniz. Tema seçimi tarayıcıda saklanır. Altın temasında karbon fiber dokusu bulunur. Telefon/tablet ve PC aynı veriyi farklı temalarla gösterebilir.

RAM sıcaklığı gösterilmez. Başlıkta bellek türü, ana alanda kullanım ve frekans bulunur. MT/s değeri Windows/SMBIOS yapılandırmasıdır; fiziksel saat ölçümü değildir. Okunmayan VRM alanı gizlenir; geçerli ölçüm gelirse görünür. Genel anakart kanalları kendi adlarını korur, fiziksel konumları tahmin edilmez.

PSU watt sensörü varsa okunan değer kullanılır. Yoksa CPU, GPU, RAM, anakart ve disklerin bileşen toplamı gösterilir. Okunmayan watt değerleri yaklaşık işareti ve Tahmini etiketi taşır. Güç ayrıntılarındaki kutulardan varsayımları düzenleyebilir, Varsayılan tahminler ile sıfırlayabilirsiniz. Gerçek sensör değeri tahminle değiştirilmez. Tahmini bileşen toplamı priz ölçümü veya PSU kapasitesi değildir; kadranın üst sayısı yalnızca grafik ölçeğidir.

Bağlantı kesilince mevcut okumalar, watt tahminleri ve grafik temizlenir. Sensör okuyucu koparsa otomatik bağlanır. Donanım değişikliği ve uyku dönüşünde tarama yenilenir; geçici olarak ayrılan donanım beş dakika sonra otomatik denenir. Başlatıcı geçerli sensör sayısını gösterir. Tanılama raporu kaldırılmıştır.

Windows 10 22H2 (19045) veya Windows 11 x64 gerekir; ARM64 hedeflenmez. Bütün fiziksel donanım modellerinde test edildiği veya her sensörün okunacağı iddia edilmez. Ayrıca .NET, Node.js veya internet gerektirmez. Kaynak kod ve üçüncü taraf bileşenlerin kaynakları uygulama klasöründeki KaynakKod.zip içindedir; lisanslar LICENSES klasöründedir.
QR bağlantısı her açılışta yenilenen 11 karakterlik erişim anahtarı kullanır. Wi-Fi/Ethernet adresi otomatik seçilir; ağ değişirse QR yenilenir. Yerel ağ yoksa bu bilgisayardaki Tarayıcıda aç düğmesi kullanılabilir. Windows ağ profili Genel ise telefon bağlantısı için güvenilir ev ağını Windows ayarlarından Özel olarak seçin. Uygulama ağ profilinizi değiştirmez. Windows yeniden başlatma isterse alt durum satırında belirtilir; bilgisayar otomatik yeniden başlatılmaz.
