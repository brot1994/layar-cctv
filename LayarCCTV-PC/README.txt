LAYAR CCTV PC  -  versi Windows dari app TV "Layar CCTV"

PASANG
 1. Ekstrak LayarCCTV-PC-Setup.zip, jalankan LayarCCTV-PC-Setup.exe (tidak perlu admin).
 2. Pertama kali jalan, Windows bisa bertanya soal Firewall: klik "Allow / Izinkan"
    supaya halaman pengaturan bisa dibuka dari laptop.

PAKAI
 - Tab "Tampilan"   : rotasi halaman CCTV dan web, sama seperti di TV.
 - Tab "Pengaturan" : halaman setting (sama dengan di TV). Juga bisa dibuka dari laptop
                      di alamat yang tertulis di kanan atas jendela (http://IP-PC:8090).
 - Impor dari TV    : di tab Pengaturan isi IP TV, klik "Ambil dari TV", periksa, lalu SIMPAN.
                      Kalau PC tidak bisa menjangkau TV: buka http://IP-TV:8090/config di laptop,
                      simpan sebagai .json, lalu "Impor dari file .json".

TOMBOL
 - F11 = layar penuh / kembali,  Esc = keluar layar penuh
 - Panah kiri/kanan = halaman sebelumnya / berikutnya
 - Klik dua kali kotak kamera = kamera itu layar penuh (rotasi berhenti); klik dua kali lagi = kembali

LOG (untuk dianalisis)
 - Di bawah halaman pengaturan: "Riwayat kejadian" dan "Log kinerja PC" (tiap menit:
   CPU aplikasi & PC, memori, fps / resolusi / putus per kamera).
 - File log & pengaturan ada di  %LOCALAPPDATA%\LayarCCTV-PC

CATATAN
 - Video diurai oleh GPU (H.264 dan H.265), jadi CPU tetap ringan.
 - Pemutar video: LibVLC (VideoLAN, LGPL). Halaman web: Microsoft Edge WebView2.
