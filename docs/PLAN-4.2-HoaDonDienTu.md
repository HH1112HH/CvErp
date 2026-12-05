# PLAN 4.2 — Hóa đơn điện tử (khung adapter + nhà cung cấp giả lập)

> **Trạng thái:** đã triển khai khung adapter + nhà cung cấp giả lập (D056, 05/12/2026). Mục 4 dưới đây là danh sách test đã có trong `EInvoiceTests`.
> **Ràng buộc (D051):** chạy local, không gọi dịch vụ trả phí và chưa có tài khoản sandbox Misa/Viettel/VNPT. Vì vậy chỉ làm **khung adapter + nhà cung cấp giả lập**, giống cách khung 3.5 để sẵn chỗ cắm LLM.
> **Rà soát logic:** D055 (05/12/2026). Khi xong ghi D056.

---

## 1. Bối cảnh

Mô-đun 2.9 hiện tại:
- Phát hành hóa đơn bản thể hiện in giấy **mô phỏng** theo quy cách cũ TT 39: mẫu `01GTKT0/001`, ký hiệu `AA/26E`, số 7 chữ số.
- Ký hiệu đã tách theo năm (`InvoiceSeries.ForDate`, D046).
- Có **hủy giữ số** + hóa đơn thay thế. `InvoiceStatus` chỉ có `Issued/Cancelled`.

Hai điểm pháp lý quyết định thiết kế (cần đối chiếu văn bản gốc trước khi chốt):

1. **NĐ 70/2025/NĐ-CP** (sửa NĐ 123, hiệu lực 01/6/2025) **bỏ việc hủy hóa đơn điện tử có sai sót**. Từ nay chỉ còn **điều chỉnh** hoặc **thay thế** (Điều 19 sửa đổi).
2. **Ngày ký số không được cách ngày lập quá 01 ngày làm việc** (NĐ 70).

## 2. Phạm vi

**Trong phạm vi:**
- Interface nhà cung cấp và 2 cài đặt: `None` (giữ chế độ in giấy mô phỏng hiện tại, mặc định) và `Mock` (giả lập).
- Máy trạng thái gửi hóa đơn và outbox gửi lại.
- Hóa đơn **điều chỉnh** và **thay thế**.
- Ký hiệu theo TT 78.
- Trang theo dõi trạng thái gửi.
- Test.

**Ngoài phạm vi:**
- Kết nối nhà cung cấp thật và chữ ký số thật (PKI).
- XML đúng chuẩn đầy đủ của cơ quan thuế; mẫu 04/SS-HĐĐT.
- Gửi email cho người mua, máy tính tiền.

## 3. Thiết kế

### 3.1 Điểm cắm

```
IEInvoiceProvider
  Name
  SendAsync(EInvoicePayload, transactionId)  -> Accepted(taxCode) | Rejected(reason) | Pending | (exception: timeout)
  GetStatusAsync(transactionId)              -> NotFound | Pending | Accepted(taxCode) | Rejected(reason)
```

- `MockEInvoiceProvider` có tính tất định để test được:
  - Chấp nhận và cấp mã CQT giả lập.
  - Từ chối khi dữ liệu sai, ví dụ MST người mua không hợp lệ.
  - Có chế độ "timeout sau khi đã nhận": phía giả lập đã lưu hóa đơn nhưng ném timeout.
  - Có chế độ "trả mã chậm": `Pending`, đến lượt tra cứu sau mới `Accepted`.
- Nhà cung cấp thật sau này chỉ cần cài đặt interface này. Tài khoản/API key lấy từ biến môi trường hoặc user-secrets, không bao giờ để trong `appsettings.json`.

### 3.2 Dữ liệu (mở rộng `Invoices`)

| Cột | Ghi chú |
|---|---|
| `Kind` | `Original / Adjustment / Replacement` |
| `AdjustmentDirection` | `Increase / Decrease` (chỉ khi `Kind = Adjustment`) |
| `RelatedInvoiceId` | hóa đơn gốc bị điều chỉnh/thay thế (thay cho `ReplacesInvoiceId` hiện có) |
| `EInvoiceStatus` | `NotApplicable / Queued / Sending / Accepted / Rejected` |
| `TransactionId` | `Guid`, **unique**, sinh một lần khi phát hành — khóa idempotency gửi sang nhà cung cấp |
| `TaxAuthorityCode` | mã của cơ quan thuế khi được chấp nhận |
| `SignedAt`, `SentAt`, `AcceptedAt` | thời điểm |
| `SendAttempts`, `LastError`, `NextAttemptAt` | phục vụ gửi lại |
| `ProviderName` | nhà cung cấp đã dùng |

`Status` cũ (`Issued/Cancelled`) giữ cho chế độ in giấy mô phỏng. Ở chế độ HĐĐT **không có trạng thái Cancelled**. Hóa đơn gốc bị thay thế hiển thị "Đã bị thay thế bởi …", suy ra từ quan hệ `RelatedInvoiceId`.

### 3.3 Luồng

1. **Phát hành** (trong transaction DB như hiện tại):
   - Cấp số do **app tự cấp** (`NumberSequenceService`, tối đa 8 chữ số), ký hiệu theo TT 78.
   - Sinh `TransactionId`, đặt `EInvoiceStatus = Queued`, ghi audit.
   - **Không gọi nhà cung cấp trong transaction.**
2. **Gửi** (job nền `EInvoiceDispatchHostedService` + nút "Gửi ngay"):
   - Lấy hóa đơn `Queued`, hoặc `Sending` quá hạn chờ.
   - **Trước khi gửi lại, luôn tra `GetStatusAsync(transactionId)`.** Nếu nhà cung cấp đã nhận thì cập nhật trạng thái, không gửi lần hai. Đây là cách chống trùng hóa đơn khi timeout.
   - Gặp lỗi tạm thời thì tăng `SendAttempts` và backoff (1 → 5 → 15 phút, tối đa N lần), sau đó báo lỗi trên trang theo dõi và chuông thông báo.
   - Bị từ chối thì `Rejected` + lý do. Người dùng lập hóa đơn **thay thế**; không sửa hóa đơn đã gửi.
3. **Ngày ký:** chỉ gửi khi hôm nay ≤ ngày lập + 1 ngày làm việc. Quá hạn thì chặn và yêu cầu lập hóa đơn mới với ngày hợp lệ.
4. **Điều chỉnh / thay thế** (thay cho nút Hủy ở chế độ HĐĐT):
   - **Thay thế:** hóa đơn mới tham chiếu hóa đơn gốc đã `Accepted`. Mỗi hóa đơn gốc chỉ bị thay thế một lần.
   - **Điều chỉnh tăng/giảm:** hóa đơn chỉ chứa phần chênh lệch, tham chiếu hóa đơn gốc. Tổng sau điều chỉnh không được âm.
   - Hóa đơn gốc chưa `Accepted` thì không điều chỉnh/thay thế được, vì chưa phát sinh trên hệ thống thuế.
   - Đơn bán gắn với hóa đơn thay thế giữ liên kết như hiện tại.
5. **Ký hiệu TT 78:**
   - Mẫu số 1 ký tự (`1` = GTGT, `2` = bán hàng). Ký hiệu 6 ký tự, ví dụ `C26TAA` (C = có mã, 26 = năm).
   - Tách theo năm bằng `InvoiceSeries.ForDate` có sẵn.
   - Chế độ in giấy mô phỏng giữ ký hiệu cũ để không đổi dữ liệu lịch sử.

### 3.4 Cấu hình

```json
"EInvoice": { "Provider": "None", "MaxAttempts": 5 }
```

- `None` = giữ nguyên hành vi 2.9.
- `Mock` = bật luồng HĐĐT với nhà cung cấp giả lập.
- Tên nhà cung cấp khác chưa được cài đặt thì báo "chưa cấu hình" (giống 3.5).

## 4. Test (~12–14)

- [x] Phát hành ở chế độ Mock: `Queued`, có `TransactionId`, số ≤ 8 chữ số, ký hiệu TT 78 đổi theo năm.
- [x] Gửi thành công: `Accepted` + mã CQT, có audit.
- [x] **Timeout sau khi nhà cung cấp đã nhận:** lần gửi lại tra trạng thái trước, chỉ 1 hóa đơn tồn tại phía nhà cung cấp.
- [x] Trả mã chậm: `Pending`, sau đó `Accepted` ở lượt tra cứu sau.
- [x] Bị từ chối: `Rejected` + lý do; không sửa được; lập thay thế được.
- [x] Lỗi tạm thời: backoff, dừng sau `MaxAttempts`, sinh cảnh báo.
- [x] Ngày ký quá 1 ngày làm việc sau ngày lập thì bị chặn.
- [x] Không có nút/endpoint Hủy ở chế độ HĐĐT; chế độ `None` vẫn hủy được như 2.9.
- [x] Thay thế: chỉ cho hóa đơn gốc `Accepted`, mỗi gốc một lần.
- [x] Điều chỉnh giảm không làm tổng âm; điều chỉnh tăng/giảm tham chiếu đúng gốc.
- [x] Không gọi nhà cung cấp trong transaction phát hành: nhà cung cấp lỗi thì hóa đơn vẫn phát hành và nằm trong hàng đợi.
- [x] Trang theo dõi + CSV trả 200; phân quyền như trang hóa đơn.

## 5. DoD

- Chế độ Mock chạy end-to-end trên UI: phát hành → gửi → được cấp mã; bị từ chối → thay thế; điều chỉnh.
- Chế độ `None` không đổi hành vi 2.9: toàn bộ test cũ vẫn xanh.
- Test mới xanh, ảnh demo trang theo dõi trạng thái.
- README/ROADMAP/vault đồng bộ; README ghi rõ **giả lập, chưa kết nối nhà cung cấp thật**.

## 6. Rủi ro / cần xác nhận

| Điểm | Cách xử lý |
|---|---|
| Diễn giải NĐ 70 lấy từ bài tổng hợp (MISA, Sapo, PwC), chưa đọc văn bản gốc | Đối chiếu Điều 19 sửa đổi trước khi code luồng điều chỉnh/thay thế |
| Mỗi nhà cung cấp có API khác nhau (ai cấp số, ký ở đâu) | Interface tối thiểu; app tự cấp số; nhà cung cấp thật có thể cần adapter cấp số riêng |
| Hóa đơn lịch sử theo TT 39 | Không chuyển đổi; chỉ hóa đơn mới ở chế độ Mock dùng TT 78 |
