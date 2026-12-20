# G502Battery

Windows 工作列電量工具。程式在本機讀取 Logitech HID++ 資料，透過 GitHub Releases 取得更新。支援 Windows 10 及 11。

## 發布第一版

1. 建立公開的 GitHub repository，把壓縮檔內的檔案放到 repository 根目錄，包含 `.github/workflows/release.yml`。
2. 到 repository 的 **Actions** → **Build and release G502Battery** → **Run workflow**，輸入 `1.3.0`。流程會建置 Windows 執行檔、建立 `v1.3.0` 標籤，並發布 Release。
3. 第一次使用時，到 **Releases** 的 **Assets** 下載並執行 `G502Battery.exe`。若舊版正在執行，先從舊版的右鍵選單選「結束」。

## 後續更新

修改程式碼並推送後，重新執行發布流程，使用更高的版號，例如 `1.3.1`。也可推送 `v1.3.1` 標籤來觸發同一個流程。

程式啟動約五秒後會檢查一次，執行期間每 30 分鐘再查，也可從右鍵選單按「檢查程式更新」。下載檔案會核對 GitHub 提供的 SHA-256、檔案大小和版本號。驗證完成後，程式會在本機啟動新版。查詢或下載失敗時，現有版本可以繼續使用。

GitHub repository 位址會在 GitHub Actions 建置時寫進程式。下載其他 repository 發布的執行檔會使用該 repository 的版本來源。一般使用者只需操作 Windows 執行檔。

## 在 Windows 上編譯

```powershell
.\build.ps1 -Version 1.3.0
```

需要 Windows 內建的 64 位元 .NET Framework 工具，輸出為 `dist/G502Battery.exe`。加上 `-Repository '你的帳號/你的儲存庫'` 可以為本機建置指定 GitHub 更新來源。
