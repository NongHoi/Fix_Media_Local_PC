# AudioFix One

Tool truy vấn sâu hệ thống âm thanh Windows 11 và sửa tận gốc lỗi âm thanh tai nghe **USB** & **Jack 3.5mm** bị nhỏ (~10% so với ban đầu) mà không dùng workaround booster.

## Nguyên nhân gốc phát hiện trên máy
1. **Tai nghe USB (`AB13X USB Audio`) bị Intel SST USB Offload (`IntcUSB`) ép Gain âm**:
   - Registry class của `Intel® Smart Sound Technology for USB Audio` (`0005`) lưu `Device_664A00200B210000_1\Gain = -33.88 dB` (`00 20 DE FF`) và `Device_A48B00200B210000_1\Gain = -24.81 dB` (`00 30 E7 FF`), trong khi `UAOLBlockListedDevices` chưa chặn `VID_0020&PID_0B21`.
2. **Jack 3.5mm (`Realtek(R) Audio`) đang bị sai phiên bản driver Realtek**:
   - Đang chạy driver generic cũ `oem114.inf` (`6.0.1.8186`, ngày `06/15/2017`) trong khi DriverStore có sẵn driver Acer OEM chuẩn khớp Hardware ID `INTELAUDIO\FUNC_01&VEN_10EC&DEV_0295&SUBSYS_10251539` là `oem73.inf` (`hdxsstacernb.inf`, `6.0.9292.1`, ngày `01/04/2022`), khớp với các gói Realtek/DTS APO 2022–2023.
3. **Xung đột APO (`Equalizer APO` + `DTS APO4x` + `RtkIntU642` / `RltkAPOU642`)**:
   - `Equalizer APO` gắn hook `LFX/GFX` bị rỗng (`PreMixChild = ""`, `!VALUE`) chồng lên `SFX/MFX` của Intel SST/DTS.
   - `DTS APO4x` có tham số `Eagle-TBHDX Input Gain = -30` và `Eagle-LC Loudness = -12`.

## Cách sử dụng
- Double-click [Start_AudioBoostOne.bat](file:///c:/Project%20Idea/audio%20for%20one/Start_AudioBoostOne.bat) hoặc chạy `bin\Release\net9.0-windows\AudioBoostOne.exe`.
- Bấm **🛠 Fix Tận Gốc Tất Cả [UAC]** ở góc phải trên (tự động backup `.reg` trước khi sửa, hỗ trợ khôi phục lại tại Tab 4).
- Chạy kiểm tra CLI không mở giao diện: `bin\Release\net9.0-windows\AudioBoostOne.exe --verify`.
