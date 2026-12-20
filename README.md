# G502Battery

Windows 工作列電量工具。程式在本機讀取 Logitech HID++ 資料，透過 GitHub Releases 取得更新。支援 Windows 10 及 11。

## 發布第一版

1. 建立公開的 GitHub repository，把壓縮檔內的檔案放到 repository 根目錄，包含 `.github/workflows/release.yml`。
2. 到 repository 的 **Actions** → **Build and release G502Battery** → **Run workflow**，輸入 `1.3.0`。流程會建置 Windows 執行檔、建立 `v1.3.0` 標籤，並發布 Release。
3. 第一次使用時，到 **Releases** 的 **Assets** 下載並執行 `G502Battery.exe`。若舊版正在執行，先從舊版的右鍵選單選「結束」。

## 後續更新

確認新版後，在 `release-version.txt` 填入更高的版號，再將 `release` 分支快轉到對應的 `main` 提交，GitHub Actions 就會發版。也可從 Actions 手動執行發布流程，或推送對應的 `v` 開頭標籤。

程式每 24 小時自動檢查一次新版，重新啟動也會沿用上次檢查時間。可在右鍵選單的「設定」→「一般與更新」手動檢查。下載檔案會核對 GitHub 提供的 SHA-256、檔案大小和版本號。驗證完成後，程式會在本機啟動新版。查詢或下載失敗時，現有版本可以繼續使用。

GitHub repository 位址會在 GitHub Actions 建置時寫進程式。下載其他 repository 發布的執行檔會使用該 repository 的版本來源。一般使用者只需操作 Windows 執行檔。

## 面板設定

在工作列面板或系統匣圖示按右鍵選「設定」。在「外觀與位置」選擇主題、外框、顏色、面板大小和位置；在「內容與排版」調整電池圖示和大小、自訂標籤、電量字型、電量前後間距及水平或垂直位移。面板寬度隨讀值調整，電量後間距預設為 4 px。調整時視窗會並列預覽使用中和待機畫面，按「套用設定」儲存。滑鼠待機時以完整灰字保留上次電量。一般頁面可控制全螢幕顯示、登入時啟動和手動重新讀取電量。

## 在 Windows 上編譯

```powershell
.\build.ps1
```

需要 Windows 內建的 64 位元 .NET Framework 工具，輸出為 `dist/G502Battery.exe`。加上 `-Repository '你的帳號/你的儲存庫'` 可以為本機建置指定 GitHub 更新來源。
