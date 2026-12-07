# 📖 Panduan Penggunaan & Instalasi PC Management System (PMS)
### Perpustakaan Umum Daerah Kabupaten Tuban

---

## 📑 Daftar Isi
1. [Gambaran Umum Sistem & Arsitektur](#1-gambaran-umum-sistem--arsitektur)
2. [Kebutuhan Sistem & Pra-Syarat](#2-kebutuhan-sistem--pra-syarat)
3. [Panduan Instalasi & Konfigurasi Server](#3-panduan-instalasi--konfigurasi-server)
   - [3.1 Menyiapkan Berkas Server](#31-menyiapkan-berkas-server)
   - [3.2 Konfigurasi Windows Defender Firewall](#32-konfigurasi-windows-defender-firewall)
   - [3.3 Menjalankan Server](#33-menjalankan-server)
   - [3.4 Mengaktifkan Auto-Start Server Saat PC Nyala](#34-mengaktifkan-auto-start-server-saat-pc-nyala)
   - [3.5 Akses Web Admin Dashboard & Kredensial](#35-akses-web-admin-dashboard--kredensial)
4. [Panduan Penggunaan Web Admin Server](#4-panduan-penggunaan-web-admin-server)
   - [4.1 Dashboard Monitoring Real-Time](#41-dashboard-monitoring-real-time)
   - [4.2 Pemantauan Layar Pemustaka (View Screen)](#42-pemantauan-layar-pemustaka-view-screen)
   - [4.3 Pengiriman Pesan Siaran (Broadcast Announcement)](#43-pengiriman-pesan-siaran-broadcast-announcement)
   - [4.4 Manajemen Pengguna & Kuota Waktu Harian](#44-manajemen-pengguna--kuota-waktu-harian)
   - [4.5 Modul Laporan & Analitik Visual (Bar, Pie, Line Charts & Ekspor)](#45-modul-laporan--analitik-visual)
   - [4.6 Pengaturan Konten Literasi (Quotes & Kesehatan)](#46-pengaturan-konten-literasi)
   - [4.7 Menu Tentang Proyek & Galeri "Jangan Lupakan Kami"](#47-menu-tentang-proyek--galeri-jangan-lupakan-kami)
5. [Panduan Instalasi Client (Workstation Pemustaka)](#5-panduan-instalasi-client-workstation-pemustaka)
   - [5.1 Instalasi Otomatis via Setup Wizard GUI](#51-instalasi-otomatis-via-setup-wizard-gui)
   - [5.2 Fitur Auto-Discovery IP Server](#52-fitur-auto-discovery-ip-server)
   - [5.3 Instalasi Alternatif via PowerShell Script](#53-instalasi-alternatif-via-powershell-script)
   - [5.4 Menonaktifkan Auto-Start Client](#54-menonaktifkan-auto-start-client)
6. [Panduan Penggunaan Client Workstation](#6-panduan-penggunaan-client-workstation)
   - [6.1 Tampilan Lockscreen & Tombol Mata Password](#61-tampilan-lockscreen--tombol-mata-password)
   - [6.2 Alur Login Pemustaka & Sesi Aktif](#62-alur-login-pemustaka--sesi-aktif)
   - [6.3 Floating Session Widget & Balon Quotes](#63-floating-session-widget--balon-quotes)
   - [6.4 Peringatan Sisa Waktu & Auto-Lock](#64-peringatan-sisa-waktu--auto-lock)
   - [6.5 Buka Kunci Darurat Petugas (Admin Unlock)](#65-buka-kunci-darurat-petugas-admin-unlock)
   - [6.6 Pengawasan Mandiri (Self-Healing Watchdog)](#66-pengawasan-mandiri-self-healing-watchdog)
7. [Pemeliharaan & Troubleshooting](#7-pemeliharaan--troubleshooting)

---

## 1. Gambaran Umum Sistem & Arsitektur

**PC Management System (PMS)** adalah solusi perangkat lunak terpadu yang dirancang khusus untuk mengelola, mengamankan, dan memantau fasilitas komputer layanan publik di **Perpustakaan Umum Daerah Kabupaten Tuban**.

Sistem ini terdiri dari dua komponen inti:
1. **Server (Pusat Kendali & Web Admin):** Aplikasi berbasis *ASP.NET Core (.NET 10)* dengan komunikasi real-time dua arah *SignalR WebSockets*, database *SQLite*, dan antarmuka web modern yang dapat diakses oleh staf perpustakaan melalui browser.
2. **Client Workstation (Komputer Pemustaka):** Aplikasi desktop native *WPF (.NET 10)* dengan antarmuka Kiosk Lockscreen, Floating Session Widget, sistem proteksi tombol/proses Windows, detektor otomatis IP server (*UDP Auto-Discovery*), dan agen penjaga ganda (*PMS.Watchdog*).

```
┌────────────────────────────────────────────────────────┐
│           JARINGAN LOKAL (LAN) PERPUSTAKAAN            │
├───────────────────────────┬────────────────────────────┤
│       KOMPUTER SERVER     │    WORKSTATION PEMUSTAKA   │
│                           │                            │
│  PCManagement.Server.exe  │         PMS.exe            │
│  - Port 5000 (HTTP/WS)    │   (Kiosk Lockscreen &      │
│  - Port 5001 (UDP Disc)   │    Floating Session Widget)│
│  - Web Admin Dashboard    │             ▲              │
│  - SQLite Database        │             │ Menjaga      │
│  - QuestPDF & ClosedXML   │      PMS.Watchdog.exe      │
│                           │   (Anti-Kill & Self-Heal)  │
└───────────────────────────┴────────────────────────────┘
```

---

## 2. Kebutuhan Sistem & Pra-Syarat

### Spesifikasi Komputer Server:
- **Sistem Operasi:** Windows 10 / Windows 11 / Windows Server 2016+ (64-bit).
- **RAM:** Minimal 4 GB (Disarankan 8 GB).
- **Ruang Harddisk:** Minimal 500 MB untuk aplikasi dan database.
- **Jaringan:** Terhubung ke Local Area Network (LAN / Wi-Fi) perpustakaan dengan IP statis/DHCP reserved.

### Spesifikasi Komputer Client (Workstation):
- **Sistem Operasi:** Windows 10 / Windows 11 (64-bit).
- **RAM:** Minimal 2 GB (Disarankan 4 GB+).
- **Resolusi Layar:** Minimal 1366 x 768 piksel.
- **Jaringan:** Berada dalam satu subnet LAN yang sama dengan Server.

> [!NOTE]
> Seluruh berkas pada direktori `Publish/` telah dikompilasi secara *self-contained* (mandiri). Komputer target **tidak wajib** mengunduh .NET SDK atau Runtime tambahan secara manual.

---

## 3. Panduan Instalasi & Konfigurasi Server

### 3.1 Menyiapkan Berkas Server
Berkas kompilasi produksi server terletak di folder:
```
C:\Cafe-Management-main\Publish\Server
```
Struktur berkas penting:
- `PCManagement.Server.exe` : Program server utama (ASP.NET Core Web API & SignalR).
- `PCManagement.Server.Watchdog.exe` : Daemon pengawas System Tray (Anti-Accidental Close & Auto-Restart Server).
- `appsettings.json` : Konfigurasi port, batas kuota, dan database.
- `cafemanagement.db` : Berkas database lokal SQLite.
- `wwwroot/` : Berkas antarmuka Web Admin (HTML, CSS, JS, Gambar).
- `Aktifkan-AutoStart.bat` : Skrip pengaktifan otomatis Server & Watchdog saat PC nyala.
- `Nonaktifkan-AutoStart.bat` : Skrip penonaktifan auto-start.

---

### 3.2 Konfigurasi Windows Defender Firewall
Agar workstation client dapat terhubung ke server, port server harus dibuka di Firewall Windows Server:
1. Buka **PowerShell sebagai Administrator**.
2. Jalankan perintah berikut:
```powershell
# Buka Port 5000 TCP (Web API & SignalR)
netsh advfirewall firewall add rule name="PC Management Server Port 5000" dir=in action=allow protocol=TCP localport=5000 profile=any

# Buka Port 5001 UDP (Auto-Discovery Broadcast)
netsh advfirewall firewall add rule name="PC Management Server Discovery Port 5001" dir=in action=allow protocol=UDP localport=5001 profile=any
```

---

### 3.3 Menjalankan Server & Watchdog
Terdapat dua cara menjalankan server:
1. **Menggunakan Server Watchdog (Sangat Disarankan):**
   - Klik dua kali pada `PCManagement.Server.Watchdog.exe`.
   - Ikon server otomatis muncul di **System Tray** (dekat jam Windows di pojok kanan bawah).
   - Jendela konsol server disembunyikan agar pustakawan tidak sengaja mengeklik tombol "X".
   - Browser otomatis membuka Web Admin Dashboard di `http://localhost:5000/admin/`.
   - Klik kanan ikon tray untuk:
     - 🌐 Buka Web Admin Dashboard
     - 👁️ Tampilkan / Sembunyikan Konsol Server (jika teknisi ingin memeriksa log)
     - 🔄 Restart Server
     - ⏹️ Hentikan Server (Wajib memasukkan Password Administrator `#admin123`)
2. **Menjalankan Konsol Langsung Secara Manual:**
   - Masuk ke folder `Publish\Server` lalu klik dua kali pada `PCManagement.Server.exe`.
   - Jendela konsol akan muncul dengan informasi:
     ```
     Now listening on: http://0.0.0.0:5000
     Application started. Press Ctrl+C to shut down.
     ```

---

### 3.4 Mengaktifkan Auto-Start Server & Watchdog Saat Pustakawan Login
Agar server dan watchdog berjalan otomatis setiap kali PC server dinyalakan atau pustakawan login ke Windows:

#### Cara 1 (Paling Praktis):
1. Buka folder `Publish\Server`.
2. Klik kanan pada [`Aktifkan-AutoStart.bat`](file:///c:/Cafe-Management-main/Publish/Server/Aktifkan-AutoStart.bat) -> pilih **Run as administrator**.
3. Selesai! Pintasan Startup Windows otomatis terpasang mengarah ke `PCManagement.Server.Watchdog.exe`, sehingga server aktif di System Tray secara aman tanpa risiko tertutup tidak sengaja.

#### Cara 2 (Manual):
1. Tekan tombol `Win + R` di keyboard, ketik `shell:startup` lalu tekan **Enter**.
2. Buat *Shortcut* baru yang mengarah ke `PCManagement.Server.Watchdog.exe`.

---

### 3.5 Akses Web Admin Dashboard & Kredensial
Buka web browser (Google Chrome, Microsoft Edge, atau Firefox) lalu akses:
- **Dari PC Server:** `http://localhost:5000/admin/index.html`
- **Dari Komputer Lain di Jaringan LAN:** `http://<IP_SERVER>:5000/admin/index.html` *(contoh: `http://192.168.1.100:5000/admin/index.html`)*

#### Kredensial Default:
| Peran (Role) | Username | Password Default | Keterangan |
|---|---|---|---|
| **Administrator** | `admin` | `#admin123` | Akses penuh seluruh modul & pengaturan |
| **Operator** | `operator` | `operator123` | Akses monitoring harian & sesi |

---

## 4. Panduan Penggunaan Web Admin Server

### 4.1 Dashboard Monitoring Real-Time (`index.html`)
- **Indikator Ringkasan:** Menampilkan total komputer, komputer online, komputer yang sedang digunakan pemustaka (*In-Session*), dan komputer terkunci/idle.
- **Kartu Workstation:** Setiap komputer client ditampilkan dalam kartu visual interaktif:
  - **Hijau:** Sedang dipakai pemustaka beserta sisa kuota waktu real-time.
  - **Kuning:** Idle / Layar terkunci menunggu pemustaka login.
  - **Abu-abu:** Offline / Komputer mati.
- **Aksi Cepat:** Staf dapat mengklik kartu komputer untuk:
  - Mengunci / Membuka kunci komputer secara manual.
  - Menambah durasi sesi pemustaka (misal: +15 menit, +30 menit).
  - Mengirim pesan langsung ke layar workstation.
  - Me-restart atau mematikan (*Shut Down*) komputer workstation dari jarak jauh.

---

### 4.2 Pemantauan Layar Pemustaka (`view-screen.html`)
Fitur ini memungkinkan staf perpustakaan mengawasi aktivitas layar workstation untuk memastikan komputer digunakan secara tertib sesuai etika perpustakaan:
- **Thumbnail Grid:** Menampilkan cuplikan layar seluruh workstation yang diperbarui secara periodik.
- **Filter Status:** Filter tampilan berdasarkan komputer yang sedang aktif berselancar (*In-Session*).
- **Mode Layar Penuh (Zoom View):** Klik thumbnail komputer mana saja untuk membuka tampilan monitor resolusi tinggi secara langsung.
- **Efisiensi Bandwidth:** Kompresi gambar JPEG otomatis memastikan monitoring berjalan lancar tanpa membebani lalu lintas jaringan LAN perpustakaan.

---

### 4.3 Pengiriman Pesan Siaran (Broadcast Announcement)
Fitur untuk memberikan pengumuman resmi ke layar seluruh workstation sekaligus:
1. Pada menu navigasi atas atau tombol aksi dashboard, klik **Kirim Siaran (Broadcast)**.
2. Tulis judul pengumuman (contoh: *"Pemberitahuan Jam Tutup Layanan Perpustakaan"*).
3. Masukkan isi pesan (contoh: *"Layanan komputer perpustakaan akan ditutup dalam 15 menit. Harap simpan berkas pekerjaan Anda."*).
4. Klik **Kirim**. Pesan akan langsung muncul secara instan di layar seluruh pemustaka.

---

### 4.4 Manajemen Pengguna & Kuota Waktu Harian (`user-management.html`)
- **Pendaftaran Pemustaka:** Tambah akun pemustaka baru berdasarkan Nomor Anggota Perpustakaan / NIK / Nama Lengkap.
- **Kebijakan Kuota Layanan Publik:** Sistem secara default memberikan kuota waktu gratis (misal: **120 menit per hari per pemustaka**).
- **Reset Kuota Otomatis:** Kuota waktu pemustaka akan disegarkan kembali setiap tengah malam secara otomatis.
- **Ganti Password:** Staf dapat membantu mereset kata sandi pemustaka yang lupa.

---

### 4.5 Modul Laporan & Analitik Visual (`reports.html`)
Modul pelaporan resmi yang dirancang rapi dengan waktu Indonesia Barat (WIB) dan identitas Kabupaten Tuban:
- **Visualisasi Multi-Chart:**
  1. **Bar Chart (Grafik Batang):** Analisis jam sibuk kunjungan pemustaka (Peak Usage Hours).
  2. **Pie Chart (Grafik Lingkaran):** Komposisi kategori pemustaka (Pelajar, Mahasiswa, Umum).
  3. **Line Chart (Grafik Garis):** Tren volume pemakaian workstation selama 7 hari terakhir.
- **Unduh Laporan Resmi:**
  - **Tombol "Unduh Ringkasan Sistem":** Menghasilkan laporan evaluasi singkat performa layanan.
  - **Tombol "Ekspor PDF":** Menghasilkan dokumen cetak resmi berlogo Pemkab Tuban (`Tubankab.png`), berstempel waktu WIB, dan format tabel formal.
  - **Tombol "Ekspor Excel":** Menghasilkan berkas spreadsheet `.xlsx` untuk rekapitulasi data dinas.

---

### 4.6 Pengaturan Konten Literasi (`quotes.html`)
- Mengatur daftar kutipan mutiara literasi membaca, motivasi belajar, dan pesan bijak tokoh nasional.
- Mengatur anjuran kesehatan mata (*Rule 20-20-20*) dan peregangan tubuh saat menggunakan komputer.
- Mengatur jeda kemunculan balon (*interval menit*) dan durasi tampil di workstation pemustaka.

---

### 4.7 Menu Tentang Proyek & Galeri "Jangan Lupakan Kami" (`about.html`)
- Menyajikan perjalanan evolusi penggarapan perangkat lunak dari analisis kebutuhan awal hingga sistem beroperasi penuh.
- Katalog rancang bangun 12 modul fitur sistem.
- **Seksi "Jangan Lupakan Kami":** Menampilkan galeri foto interaktif kenangan dedikasi tim mahasiswa pengembang selama bertugas di Perpustakaan Tuban dengan fitur *lightbox fullscreen preview*.

---

## 5. Panduan Instalasi Client (Workstation Pemustaka)

### 5.1 Instalasi Otomatis via Setup Wizard GUI
Instalasi pada workstation pemustaka telah disederhanakan melalui wizard grafis modern:
1. Pastikan komputer server sudah menyala dan terhubung ke jaringan LAN yang sama.
2. Salin folder `Publish/Client` ke flashdisk atau buka melalui shared folder jaringan.
3. Masuk ke folder `Publish\Client`.
4. Klik kanan pada [`Setup.bat`](file:///c:/Cafe-Management-main/Publish/Client/Setup.bat) -> pilih **Run as administrator**.
5. Jendela **PC Management Client Setup Wizard** akan terbuka:
   - **Langkah 1 (Selamat Datang):** Klik *Lanjut*.
   - **Langkah 2 (Lokasi Instalasi):** Secara default akan dipasang ke:
     `C:\Program Files\Perpusda Tuban\PC Management Client`
   - **Langkah 3 (Koneksi Server):**
     Sistem secara otomatis menjalankan **UDP Auto-Discovery** untuk mendeteksi IP Server di jaringan. Jika ditemukan, alamat server akan langsung terisi otomatis. Anda juga dapat mengetik IP Server secara manual jika diinginkan.
   - **Langkah 4 (Keamanan & Startup):**
     Pastikan opsi *Startup Otomatis (Task Scheduler & Registry Run)* dan *Firewall Rule* tercentang.
   - **Langkah 5 (Eksekusi Pemasangan):**
     Klik *Pasang Sekarang*. Wizard akan menyalin berkas, memperbarui konfigurasi, dan mendaftarkan pengawas mandiri (*Watchdog*).
   - **Langkah 6 (Selesai):** Klik *Selesai*. Aplikasi client akan langsung aktif.

---

### 5.2 Fitur Auto-Discovery IP Server
Client memiliki fitur canggih pencarian server otomatis:
- Client memancarkan paket broadcast UDP ke subnet jaringan lokal pada port `5001`.
- Server merespons dengan metadata alamat IP dan status aktifnya.
- Client secara otomatis mengalibrasi koneksi ke server tanpa mengharuskan teknisi menghafal atau mengetik ulang alamat IP di setiap workstation.

---

### 5.3 Instalasi Alternatif via PowerShell Script
Jika ingin melakukan instalasi cepat berbasis baris perintah (*silent/scripted*):
1. Buka PowerShell Administrator pada workstation.
2. Jalankan perintah:
```powershell
cd "C:\Cafe-Management-main\Publish\Client"
.\Install-Client.ps1 -ServerIP "192.168.1.100" -Port 5000
```

---

### 5.4 Menonaktifkan Auto-Start Client
Jika workstation sedang memerlukan pemeliharaan teknis (*maintenance/service*) dan auto-start client perlu dimatikan sementara:
1. Masuk ke folder instalasi client atau folder rilis `Publish\Client`.
2. Klik kanan pada [`Disable-Startup.bat`](file:///c:/Cafe-Management-main/Publish/Client/Disable-Startup.bat) -> pilih **Run as administrator**.
3. Skrip akan secara bersih menghapus Task Scheduler `PCManagementWatchdog`, entri Registry Run, serta shortcut Startup.

---

## 6. Panduan Penggunaan Client Workstation

### 6.1 Tampilan Lockscreen & Tombol Mata Password
Saat workstation dinyalakan, layar akan langsung terkunci secara aman dengan antarmuka Kiosk resmi:
- **Logo Resmi:** Lambang Pemerintah Kabupaten Tuban & tulisan *Perpustakaan Umum Daerah Kabupaten Tuban*.
- **Status Jaringan:** Menunjukkan status koneksi ke server (*Terhubung* / *Menghubungkan*).
- **Form Login:** Tempat pemustaka memasukkan Nomor Kartu/Username dan Password.
- **Tombol Mata (Hide/Unhide Password):**
  - Ikon mata di sisi kanan kolom password dapat diklik untuk memperlihatkan teks password asli guna menghindari salah ketik.
  - Mengklik sekali lagi akan menyembunyikan password kembali (*bullet mask*).

---

### 6.2 Alur Login Pemustaka & Sesi Aktif
1. Pemustaka duduk di workstation dan melihat layar kunci.
2. Pemustaka mengetikkan kredensial akun yang telah didaftarkan oleh staf perpustakaan.
3. Klik tombol **Masuk (Login)**.
4. Server memverifikasi sisa kuota harian pemustaka:
   - Jika kuota masih tersedia, lockscreen akan memudar (*fade-out*) dan desktop Windows terbuka sepenuhnya.
   - Sesi waktu pemustaka mulai berjalan.

---

### 6.3 Floating Session Widget & Balon Quotes
- **Floating Session Widget:**
  - Sebuah widget kecil transparan melayang di sudut layar workstation.
  - Menampilkan nama pemustaka, sisa waktu pemakaian, dan tombol **Selesai / Logout**.
  - Widget tidak mengganggu pengetikan atau aplikasi lain yang sedang dibuka.
- **Balon Quotes & Kesehatan (Quote Bubble):**
  - Muncul secara berkala di sudut kanan bawah desktop.
  - Memberikan petikan kata-kata motivasi literasi membaca dan pengingat kesehatan (seperti anjuran istirahat mata atau peregangan ringan).

---

### 6.4 Peringatan Sisa Waktu & Auto-Lock
- **Notifikasi Waktu Menipis:** Sistem memunculkan notifikasi peringatan saat sisa waktu pemustaka tinggal **5 menit** dan **1 menit**, mengingatkan pemustaka untuk segera menyimpan dokumen/pekerjaan mereka.
- **Kunci Otomatis (Auto-Lock):** Saat kuota waktu harian habis, sistem otomatis menutup sesi dan mengunci kembali desktop Windows ke tampilan Lockscreen.

---

### 6.5 Buka Kunci Darurat Petugas (Admin Unlock)
Jika staf perpustakaan perlu membuka workstation untuk keperluan teknis, pembaruan software, atau darurat tanpa login pemustaka:
1. Pada tampilan Lockscreen, tekan kombinasi tombol keyboard:
   ```
   Ctrl + Alt + U
   ```
   *(Atau klik ikon pengaturan di sudut layar).*
2. Kotak dialog **PIN / Password Admin** akan muncul.
3. Masukkan password admin:
   ```
   #admin123
   ```
4. Klik **Buka Kunci**. Desktop Windows akan terbuka dalam mode administratif tanpa batasan waktu kuota pemustaka.

---

### 6.6 Pengawasan Mandiri (Self-Healing Watchdog)
Client dilindungi oleh proses independen bernama `PMS.Watchdog.exe`:
- **Anti-Kill:** Memblokir tombol berbahaya seperti `Ctrl+Alt+Del`, tombol Windows, `Alt+Tab`, dan `Alt+F4` saat layar terkunci.
- **Pemulihan Otomatis:** Jika aplikasi client ditutup paksa melalui Task Manager atau mengalami kendala tak terduga, Watchdog akan secara otomatis meluncurkan kembali aplikasi client dalam kurun waktu kurang dari 3 detik.

---

## 7. Pemeliharaan & Troubleshooting

### Q1: Client menampilkan status "Menghubungkan ke Server..." dan tidak kunjung terhubung?
- **Penyebab:** Komputer server belum aktif, kabel LAN terputus, atau diblokir firewall.
- **Solusi:**
  1. Pastikan PC Server sudah menyala dan aplikasi server sedang berjalan.
  2. Pastikan kedua komputer berada dalam satu jaringan lokal yang sama.
  3. Periksa aturan Windows Firewall di PC Server (buka port `5000` TCP dan `5001` UDP sesuai panduan Bab 3.2).
  4. Coba tes koneksi dari client menggunakan browser ke `http://<IP_SERVER>:5000/admin/index.html`.

### Q2: Bagaimana cara mengubah alamat IP Server pada Client yang sudah terpasang?
- **Cara 1:** Buka Lockscreen, tekan tombol pengaturan / `Ctrl + Alt + U`, masukkan PIN `#admin123`, lalu pilih menu *Konfigurasi Server*.
- **Cara 2:** Buka berkas `appsettings.json` di folder instalasi client (`C:\Program Files\Perpusda Tuban\PC Management Client\appsettings.json`), ubah nilai `ServerSettings.BaseUrl` ke IP baru (misal: `"http://192.168.1.50:5000"`), lalu simpan.

### Q3: Bagaimana cara membuat salinan cadangan (Backup) data sistem?
- Seluruh data akun pengguna, riwayat sesi, dan pengaturan tersimpan dalam satu berkas database SQLite:
  ```
  C:\Cafe-Management-main\Publish\Server\cafemanagement.db
  ```
- Cukup salin berkas `cafemanagement.db` ke media penyimpanan eksternal (Flashdisk / Google Drive / Harddisk Cadangan) secara berkala (misal: seminggu sekali).

### Q4: Apakah database aman jika listrik padam tiba-tiba?
- SQLite menggunakan mode jurnal *WAL (Write-Ahead Logging)* yang tahan terhadap pemadaman listrik mendadak (*ACID compliant*), sehingga meminimalkan risiko kerusakan data.

---

*Dokumen ini disusun sebagai panduan operasional resmi implementasi PC Management System (PMS) di Perpustakaan Umum Daerah Kabupaten Tuban.*

