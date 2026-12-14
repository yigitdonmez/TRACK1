# 🏁 TRACK1: Real-Time Multiplayer Music Quiz

[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](https://opensource.org/licenses/MIT)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](#)
[![SignalR](https://img.shields.io/badge/SignalR-Real--time-orange?logo=signalr&logoColor=white)](#)
[![Vanilla JS](https://img.shields.io/badge/Frontend-Vanilla_JS-F7DF1E?logo=javascript&logoColor=black)](#)

---

## 🎵 About The Game
**TRACK1** is a fast-paced, real-time "Party Game" where you test your music knowledge against your friends. Imagine the excitement of a live game show, right in your browser. 

Players join a live lobby using a unique code, collaboratively vote on a music category (e.g., "Rock" or "The Weeknd"), and race against the clock to guess the playing song. With explosive visual feedback for winning streaks, a dynamic scoring system that rewards speed, and a flawless bilingual (EN/TR) interface, TRACK1 is designed to be highly competitive and incredibly fun. 

---

## 🎵 Oyun Hakkında
**TRACK1**, arkadaşlarınızla bir araya gelip müzik bilginizi yarıştırdığınız, yüksek tempolu ve gerçek zamanlı bir "Party Game"dir. Bir bilgi yarışmasının canlı heyecanını doğrudan tarayıcınıza taşır.

Oyuncular benzersiz bir kodla canlı lobiye katılır, ortaklaşa bir müzik kategorisi (örn. "Rock" veya "Manga") belirler ve çalan şarkıyı en hızlı tahmin eden olmak için zamana karşı yarışırlar. Üst üste doğru bilenleri ödüllendiren "Alev" (Streak) sistemi, hızı ödüllendiren dinamik puanlaması ve kusursuz çift dilli (TR/EN) arayüzü ile TRACK1, son derece rekabetçi ve eğlenceli olacak şekilde tasarlanmıştır.

---

## 📸 Screenshots / Ekran Görüntüleri

![Welcome screen / Karşılama ekranı](docs/screenshots/welcome.jpg)

| Lobby / Lobi | In game / Oyun |
|---|---|
| ![Lobby with room code and category suggestion](docs/screenshots/lobby.jpg) | ![Game screen with spinning record, progress rings and tracklist options](docs/screenshots/game.jpg) |
| **On a streak / Seride** | **Streak broken / Seri bozuldu** |
| ![Streak banner and the record on fire](docs/screenshots/streak.jpg) | ![Streak broken banner](docs/screenshots/break.jpg) |
| **Champion / Şampiyon** | **Mobile / Mobil** |
| ![Victory screen with the fastest track's cover on the record](docs/screenshots/victory.jpg) | <img src="docs/screenshots/mobile-game.jpg" alt="Mobile game screen" width="300"> |

* **The record / Plak:** spins while the song plays. The green ring shows the song's progress, the orange ring drains over the 2.5s window for double points. / Şarkı çalarken döner. Yeşil halka şarkının ilerlemesini, turuncu halka 2 kat puan için kalan 2,5 saniyeyi gösterir.
* **Streaks / Seriler:** 3, 4 and 5+ correct answers in a row set the record on fire and speed it up; everyone sees a banner, and breaking a streak scratches the record. / Üst üste 3, 4 ve 5+ doğru cevap plağı alev aldırır ve hızlandırır; herkes bir bant görür, seri bozulunca plak cızırt diye geri seker.
* **Keyboard / Klavye:** answer with keys 1–4. / 1–4 tuşlarıyla cevap verilebilir.

---

## 🇬🇧 English Description

### 🏗️ Technical Architecture & Engineering Decisions

#### 1. "Dumb Server, Smart Client" (Event-Driven Logic)
The server acts strictly as an **event dispatcher**. It does not push translated strings; instead, it broadcasts raw events (e.g., `PlayerGuessedEvent`). 
* **Benefit:** This allows the UI to handle localization (`i18n`) independently, significantly reducing server-side complexity and payload size.

#### 2. Solving Asynchronous Race Conditions
In a game where the fastest click wins, answers from different players arrive at the same moment. Without coordination two players could both score on the same question, a question could be skipped, or a late click on the previous question could lock a player out of the next one.
* **The Fix:** Every room has its own lock (`SemaphoreSlim`), so all state changes in a room are processed one at a time, and every question carries an id, so clicks meant for an earlier question are ignored. The correct answer is never sent to clients.

#### 3. Ghost Connection Management
Unexpected disconnections (closing tabs/network drops) can lead to stale game states.
* **The Fix:** Custom `OnDisconnectedAsync` logic performs atomic cleanup, reassigns "Host" privileges instantly, and prevents game-breaking deadlocks by recalculating active player requirements.

### 🛠️ Tech Stack
* **Backend:** C#, ASP.NET Core 10.0, SignalR.
* **Frontend:** HTML5, Modern CSS (vinyl record & race-tower design, Archivo typeface), Vanilla JavaScript.
* **Data Source:** iTunes Search API (Audio previews & Covers).

---

## 🇹🇷 Türkçe Açıklama

### 🏗️ Teknik Mimari ve Mühendislik Kararları

#### 1. "Dilsiz Sunucu, Akıllı İstemci" (Olay Tabanlı Mantık)
Sunucu tamamen bir **olay dağıtıcısı** olarak çalışır. Sunucu üzerinden metin yollamak yerine ham olaylar (`PlayerGuessedEvent`) yayınlanır.
* **Avantaj:** Bu mimari, frontend'in dil çevirilerini (`i18n`) ve görselleştirmeyi bağımsız yönetmesini sağlar, sunucu yükünü minimize eder.

#### 2. Asenkron Yarış Durumu (Race Condition) Çözümü
En hızlı tıklayanın kazandığı bir oyunda farklı oyunculardan gelen cevaplar aynı anda sunucuya ulaşır. Koordinasyon olmadan iki oyuncu aynı sorudan puan alabilir, bir soru atlanabilir ya da önceki soruya ait geç bir tıklama oyuncuyu sonraki soruda kilitleyebilir.
* **Çözüm:** Her odanın kendi kilidi (`SemaphoreSlim`) vardır; odadaki tüm durum değişiklikleri sırayla işlenir. Her soru bir kimlik taşır, önceki soruya ait tıklamalar yok sayılır. Doğru cevap istemciye hiç gönderilmez.

#### 3. Hayalet Bağlantı (Ghost Connection) Yönetimi
Aniden kopan bağlantıların oyunu dondurmasını engellemek için `OnDisconnectedAsync` metodunda atomik temizlik işlemleri yapılır ve "Host" yetkisi kalan oyunculara anında devredilir.

---

## 🚀 Setup / Kurulum

### Prerequisites / Gereksinimler
* [.NET 10.0 SDK](https://dotnet.microsoft.com/download) or later. / veya daha yenisi.

### Step-by-Step / Adım Adım

**1. Clone the repository / Repoyu indirin:**
    ```git clone https://github.com/yigitdonmez/TRACK1.git```

**2. Go to project folder / Proje klasörüne girin:**
    ```cd TRACK1```

**3. Restore & Run / Çalıştırın:**
    ```dotnet run```

**4. Play / Oynayın:**
Open your browser and go to localhost address seen on your terminal. You can test this by opening two tabs side-by-side to invite your friends. / Tarayıcınızı açın ve terminalinizde görünen localhost adresine gidin. Arkadaşlarınızı davet etmek için yan yana iki sekme açarak test edebilirsiniz.

---

## 📅 Roadmap / Yol Haritası

- [ ] **Spotify Integration / Spotify Entegrasyonu:** Move beyond 30s previews to full library access. *(30 saniyelik önizlemelerden tam kütüphane erişimine geçiş.)*
- [ ] **Global Leaderboard / Küresel Skor Tablosu:** Persistent worldwide rankings using Redis. *(Redis kullanarak dünya çapında kalıcı skor tablosu oluşturulması.)*
- [ ] **Cloud Deployment / Bulut Dağıtımı (Canlıya Alma):** Containerize with Docker and deploy via Azure App Service or AWS. *(Projeyi Docker ile konteynerize edip Azure veya AWS üzerinden global erişime açmak.)*
- [ ] **CI/CD Pipeline / Sürekli Entegrasyon:** Automated testing and deployment using GitHub Actions. *(GitHub Actions ile koda eklenen her yeni özelliğin sunucuya otomatik olarak güncellenmesi.)*
- [ ] **Lobby Settings / Gelişmiş Lobi Ayarları:** Dedicated configuration area for hosts to modify game rules (e.g., round time, target score). *(Oda kurucularının tur süresi, hedef puan gibi oyun kurallarını değiştirebileceği ayarlar menüsü.)*
- [ ] **Custom Rooms / Özel Odalar:** Password-protected private lobby support. *(Şifreli ve dışarıya kapalı özel lobi kurma desteği.)*
- [ ] **Language Support / Genişletilmiş Dil Desteği:** Expanding i18n support with new language options. *(Mevcut i18n altyapısına yeni dil seçenekleri eklenmesi.)*

---

## 📄 License / Lisans
Bu proje **MIT Lisansı** ile lisanslanmıştır. Detaylar için `LICENSE` dosyasına bakabilirsiniz.

---

**Developer:** [Salih Yiğit Dönmez](https://github.com/yigitdonmez)  
**Affiliation:** Istanbul Technical University (ITU) - Computer Engineering
