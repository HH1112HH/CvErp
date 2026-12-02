# PLAN 2.8 — Khung chứng từ in ký & lưu trữ đối chiếu (kèm 2.9 Bán hàng & hóa đơn)

> **Trạng thái:** 2.8 **đã triển khai xong** (D035, 02/12/2026); 2.9 là bước tiếp theo.
> **Thứ tự thực hiện:** 2.5 → 2.6 → **2.8** → 2.9.
> **Mẫu tham chiếu thực tế:** [`docs/references/hoadonmau.png`](references/hoadonmau.png).

---

## 1. Bối cảnh & mục tiêu

1. **Phê duyệt số cần căn cứ giấy:** 2.7 đã bắt buộc maker ≠ checker, nhưng thực tế nghiệp vụ là người có thẩm quyền chỉ bấm "Duyệt" **sau khi bản giấy đã được ký tay** và luân chuyển qua các phòng ban. Thiếu khung in/giấy ký thì luồng duyệt số thiếu căn cứ thực tế.
2. **Đối chiếu hằng năm:** hóa đơn, phiếu nhập/xuất kho, biên bản là chứng từ để kế toán và cơ quan kiểm sát đối chiếu. Hệ thống cần in đúng quy cách + lưu được bản scan đã ký.
3. **Thay đổi theo thời gian:** công ty đổi tên/điện thoại/phòng ban — chứng từ đã lập **không được "ngầm thay đổi"** theo thông tin mới; bản in phải đúng thông tin tại ngày lập.
4. **Hóa đơn bán hàng/GTGT:** khi có mô-đun bán hàng (2.9), hóa đơn phải đủ trường pháp lý và in đúng quy cách NĐ 123/2020 + TT 78/2021.

## 2. Quyết định chốt (D031)

| # | Quyết định | Nội dung |
|---|---|---|
| 1 | Vị trí roadmap | Thêm **2.8** (7–9 ngày) sau 2.6; **2.9** (5–7 ngày) sau 2.8. Thứ tự GĐ2: 2.7 → 2.5 → 2.6 → 2.8 → 2.9 |
| 2 | Scan trước khi duyệt | Approve khi chưa có scan bản ký → **chỉ cảnh báo**, không chặn (nhất quán cách xử lý lô quá hạn ở 2.5) |
| 3 | Phạm vi hóa đơn | 2.9 làm **khung dữ liệu + in giấy đúng quy cách NĐ 123**; tích hợp hóa đơn điện tử qua nhà cung cấp (Misa/Viettel/VNPT) để **Giai đoạn 4** — không mock giả tích hợp thật |
| 4 | Kiến trúc mẫu | Mẫu chứng từ là **thư viện template cấu hình + clone được**, không hard-code bố cục — để tái tạo được mẫu của bất kỳ công ty nào |
| 5 | Khối chữ ký | Cấu hình theo từng loại chứng từ (mẫu thật có 5 vai trò, phiếu nhập sẽ khác phiếu xuất), không cố định |
| 6 | Hồ sơ công ty | `CompanyProfiles` theo khoảng hiệu lực; phòng ban/user gắn phòng ban có lịch sử |

## 3. Phạm vi

**Trong phạm vi 2.8:** hồ sơ công ty versioned; phòng ban + lịch sử chức vụ; thư viện mẫu + khối chữ ký; in A4 print-ready cho 7 loại chứng từ; đính kèm scan bản ký; cảnh báo khi duyệt chưa scan; trang lưu trữ tra cứu đối chiếu hằng năm.

**Trong phạm vi 2.9:** khách hàng, đơn hàng bán, phiếu xuất bán, hóa đơn GTGT/hóa đơn bán hàng (khung dữ liệu + in quy cách NĐ 123).

**Ngoài phạm vi (ghi nhận cho GĐ4):** tích hợp e-invoice thật (cần tài khoản nhà cung cấp), chữ ký số, khổ in A5/in nhiệt, multi-branch.

## 4. Phân tích mẫu tham chiếu (`hoadonmau.png`)

### 4.1 Thông tin chung

- Tên: **PHIẾU XUẤT KHO KIÊM VẬN CHUYỂN NỘI BỘ** — "Bản thể hiện của phiếu xuất kho điện tử".
- Mẫu số `03XKNB0/002`, ký hiệu `AA/16E`, số `0000001` (in đỏ), ngày 25/07/2018.
- Đơn vị: TẬP ĐOÀN VIỄN THÔNG QUÂN ĐỘI (Viettel), MST `0100109106`; hệ thống phát hành S-Invoice; có dấu **"Signature valid — Ký bởi TẬP ĐOÀN VIỄN THÔNG QUÂN ĐỘI"**.

### 4.2 Bố cục 6 khối (từ trên xuống)

| # | Khối | Thành phần trong mẫu |
|---|---|---|
| ① | Header 3 cột | Trái: logo + "S-Invoice — Giải pháp hóa đơn thông minh" · Giữa: tiêu đề 3 dòng + "Ngày 25 tháng 07 năm 2018" · Phải: Mẫu số, Ký hiệu, Số (đỏ) |
| ② | Thông tin bên bán | Đơn vị bán hàng · Địa chỉ · Số tài khoản (QDS12321 - BIDV Test) · Điện thoại · Fax · Email · Website · Mã số thuế |
| ③ | Căn cứ pháp lý | Căn cứ lệnh điều động số/ngày; của; về việc; Hợp đồng số; Họ tên người vận chuyển; Phương tiện vận chuyển; Xuất tại kho; Nhập tại kho; Quyết định giá số |
| ④ | Bảng hàng hóa 7 cột | STT · Tên nhãn hiệu, quy cách phẩm chất (sản phẩm, hàng hóa) · Mã số · ĐVT · Số lượng · Đơn giá · Thành tiền; dòng **Tổng cộng** |
| ⑤ | Khối chữ ký 5 ô | Người nhận hàng · Người lập phiếu · Thủ kho xuất · Kế toán bán hàng · Thủ trưởng đơn vị (Ký, đóng dấu) + dấu xác thực điện tử góc phải |
| ⑥ | Footer 3 dòng | "(Cần kiểm tra, đối chiếu khi lập, giao, nhận hóa đơn)" · đơn vị cung cấp dịch vụ HĐĐT (Viettel, MST) · URL tra cứu `sinvoice.viettel.vn/tracuuhoadon` + mã tra cứu |

Số liệu mẫu: Lenovo 10 × 1.000.000 = 10.000.000; Dell 20 × 2.000.000 = 40.000.000; **Tổng cộng 50.000.000**. Không có dòng thuế/tiền bằng chữ (vì là phiếu nội bộ, không phải hóa đơn GTGT).

### 4.3 Điểm thiết kế rút ra

1. **Khối chữ ký thực tế có 5 vai trò** (nhiều hơn mô tả ban đầu: thêm "Kế toán bán hàng"; là "Thủ kho xuất" chứ không phải thủ kho nhập) → danh sách chữ ký phải **cấu hình theo loại chứng từ và chiều nhập/xuất**.
2. **Khối căn cứ pháp lý** là phần đặc thù của phiếu vận chuyển nội bộ (lệnh điều động, hợp đồng, phương tiện...) → cần section riêng, các cặp nhãn–giá trị bật/tắt được.
3. Trường **Mẫu số / Ký hiệu / Số** tách riêng, số in đỏ — dùng lại cho hóa đơn 2.9.
4. Có 2 chế độ: **bản in ký tay** (mục tiêu của 2.8) và **bản thể hiện điện tử có dấu xác thực** (dành cho e-invoice GĐ4).

## 5. Thiết kế dữ liệu (2.8)

### 5.1 `CompanyProfile` — hồ sơ công ty theo khoảng hiệu lực

| Cột | Ý nghĩa |
|---|---|
| `Id` | PK |
| `Name`, `ShortName`, `TaxCode` | tên, viết tắt, mã số thuế |
| `Address`, `Phone`, `Fax`, `Email`, `Website` | liên hệ |
| `BankName`, `BankAccount` | ngân hàng |
| `RepresentativeName`, `RepresentativeTitle` | người đại diện + chức danh (thủ trưởng) |
| `LogoPath` | ảnh logo in trên phiếu |
| `EffectiveFrom`, `EffectiveTo` | khoảng hiệu lực; `EffectiveTo` null = đang hiệu lực |

Quy tắc: tại một thời điểm chỉ có ≤ 1 bản hiệu lực; **sửa thông tin = đóng bản cũ + tạo bản mới**; render chứng từ lấy bản có `EffectiveFrom ≤ ngày lập < EffectiveTo`.

### 5.2 `Department` + `UserDepartment` — phòng ban hiệu lực theo thời gian

- `Department` (Id, Code, Name, EffectiveFrom, EffectiveTo).
- `UserDepartment` (UserId, DepartmentId, JobTitle, EffectiveFrom, EffectiveTo) — user đổi phòng ban/chức danh thì đóng khoảng cũ, tạo khoảng mới. Chứng từ cũ in ra vẫn giữ đúng phòng ban/chức danh tại ngày lập.

### 5.3 `DocumentTemplate` — mẫu chứng từ cấu hình

| Cột | Ý nghĩa |
|---|---|
| `Id`, `Code`, `Name` | mã duy nhất (`STOCK_IN`, `STOCK_OUT`, `STOCK_OUT_TRANSPORT`, `TRANSFER_NOTE`, `MATERIAL_ISSUE`, `PROD_ORDER`, `STOCKTAKE`, `INVOICE_VAT`, `INVOICE_SALES`...) |
| `PaperSize`, `Orientation` | A4 dọc (giai đoạn này) |
| `CopiesCount` | số liên in (2 liên, 3 liên...) |
| `HeaderConfig` (JSON) | logo trái, tiêu đề giữa, mẫu số/ký hiệu/số bên phải (màu đỏ) |
| `PartyConfig` (JSON) | nhãn + trường bên bán (và bên mua — dùng cho 2.9) |
| `LegalBasisFields` (JSON) | danh sách cặp nhãn–giá trị: "Căn cứ lệnh điều động số", "Hợp đồng số", "Họ tên người vận chuyển"... |
| `TableColumns` (JSON) | cột bảng hàng hóa (STT, tên/quy cách, mã số, ĐVT, số lượng, đơn giá, thành tiền) |
| `TotalsConfig` (JSON) | tổng tiền; 2.9 bật thêm thuế suất/tiền thuế/tổng thanh toán/tiền bằng chữ |
| `SignatureBlocks` (JSON) | danh sách khối ký: `{Label, SubLabel, Role, Stamp?}` — ví dụ `{Người lập phiếu, (Ký, ghi rõ họ tên), ...}`; `Stamp=true` cho ô "Thủ trưởng đơn vị (Ký, đóng dấu)" |
| `FooterConfig` (JSON) | ghi chú đối chiếu + đơn vị cung cấp dịch vụ + URL/mã tra cứu |
| `IsActive` | bật/tắt |

### 5.4 `DocumentAttachment` — bản scan đã ký

| Cột | Ý nghĩa |
|---|---|
| `Id` | PK |
| `DocumentType` | StockDocument / MaterialIssue / ProductionOrder / SalesOrder / Invoice... |
| `DocumentId` | khóa ngoại chứng từ |
| `FileName`, `ContentType`, `FileSize`, `StoragePath` | file (jpg/png/pdf, ≤ 10 MB) |
| `IsSignatureScan` | true = bản scan ký tay (điều kiện cho cảnh báo khi duyệt) |
| `UploadedById`, `UploadedAt` | audit |

### 5.5 View báo cáo

- `vw_DocumentArchive`: chứng từ theo loại/năm/trạng thái/có-scan — dùng cho trang tra cứu và có thể đưa vào Power BI.

## 6. Template engine — 7 section chuẩn

### 6.1 Danh sách section

```
HeaderSection     → logo | tiêu đề | mẫu số + ký hiệu + số (đỏ)
PartyInfoSection  → bên bán (2.8) + bên mua (2.9)
LegalBasisSection → các cặp nhãn–giá trị cấu hình được
LineTableSection  → cột cấu hình được + dòng tổng
TotalsSection     → tổng tiền / thuế / tiền bằng chữ (bật theo loại)
SignatureSection  → danh sách block {nhãn, phụ đề, vai trò, đóng dấu?}
FooterSection     → ghi chú + URL tra cứu + mã tra cứu
```

### 6.2 Ví dụ cấu hình phiếu xuất kho kiêm vận chuyển nội bộ (rút gọn)

```json
{
  "Code": "STOCK_OUT_TRANSPORT",
  "Name": "Phiếu xuất kho kiêm vận chuyển nội bộ",
  "CopiesCount": 3,
  "HeaderConfig": {
    "TitleLines": ["PHIẾU XUẤT KHO", "KIÊM VẬN CHUYỂN NỘI BỘ"],
    "SubTitle": "Bản thể hiện của phiếu xuất kho",
    "FormNumber": "03XKNB0/002",
    "Symbol": "AA/16E",
    "NumberColor": "red"
  },
  "PartyConfig": {
    "Seller": { "Label": "Đơn vị bán hàng", "Fields": ["Name","Address","BankAccount","Phone","Fax","Email","Website","TaxCode"] }
  },
  "LegalBasisFields": [
    { "Label": "Căn cứ lệnh điều động số", "Binding": "DispatchNumber" },
    { "Label": "của", "Binding": "DispatchBy" },
    { "Label": "Họ tên người vận chuyển", "Binding": "TransporterName" },
    { "Label": "Phương tiện vận chuyển", "Binding": "Vehicle" },
    { "Label": "Xuất tại kho", "Binding": "FromWarehouse" },
    { "Label": "Nhập tại kho", "Binding": "ToWarehouse" },
    { "Label": "Hợp đồng số", "Binding": "ContractNumber" },
    { "Label": "Quyết định giá số", "Binding": "PricingDecisionNumber" }
  ],
  "TableColumns": ["Index", "ItemName", "ItemCode", "Unit", "Quantity", "UnitPrice", "Amount"],
  "TotalsConfig": { "ShowTotal": true, "ShowTax": false, "ShowAmountInWords": false },
  "SignatureBlocks": [
    { "Label": "Người nhận hàng", "SubLabel": "(Ký, ghi rõ họ tên)" },
    { "Label": "Người lập phiếu", "SubLabel": "(Ký, ghi rõ họ tên)" },
    { "Label": "Thủ kho xuất", "SubLabel": "(Ký, ghi rõ họ tên)" },
    { "Label": "Kế toán bán hàng", "SubLabel": "(Ký, ghi rõ họ tên)" },
    { "Label": "Thủ trưởng đơn vị", "SubLabel": "(Ký, đóng dấu)", "Stamp": true }
  ],
  "FooterConfig": {
    "Notes": ["(Cần kiểm tra, đối chiếu khi lập, giao, nhận chứng từ)"],
    "LookupUrl": "https://<domain>/tracuu/<documentNumber>",
    "LookupCode": "<mã tra cứu nếu là chứng từ điện tử>"
  }
}
```

### 6.3 Quy tắc render

- Header bên bán luôn lấy từ `CompanyProfile` hiệu lực tại **ngày lập chứng từ**.
- Chức danh/người ký hiển thị theo `UserDepartment` tại ngày lập.
- Số chứng từ lấy từ dữ liệu thật (PN-2026-xxxx...); Mẫu số/Ký hiệu lấy từ template (hóa đơn 2.9 sẽ có series riêng).
- Mọi dòng tiền định dạng `#,##0` kiểu Việt Nam; trang in CSS `@media print`, không có sidebar/menu.

### 6.4 Clone template

- `CopyTemplate(sourceId, newCode, newName)`: sao chép nguyên cấu hình JSON, đổi code/tên → chỉnh tiếp để "làm tương tự mẫu công ty khác".
- Mẫu chuẩn NĐ 123 (hóa đơn GTGT, hóa đơn bán hàng) seed sẵn cho 2.9.

## 7. Luồng nghiệp vụ (kết nối với 2.7)

```
Lập chứng từ (Nháp)
   → In bản giấy A4 (view in, đúng template)
   → Luân chuyển phòng ban, ký tay
   → Submit (người trình)
   → Upload scan bản đã ký (DocumentAttachment, IsSignatureScan = true)
   → Approve (người khác, theo hạn mức 2.7)
        ├─ đã có scan  → duyệt bình thường
        └─ chưa có scan → duyệt vẫn thành công + cảnh báo "Phiếu chưa đính kèm bản ký"
   → Ghi sổ (ghi nhận), chứng từ vào kho lưu trữ
```

## 8. Giao diện & route (2.8)

| Route | Màn hình |
|---|---|
| `/Print/StockDocument/{id}` (và biến thể cho từng loại) | View in A4, nút In/PDF trình duyệt |
| `/Admin/CompanyProfiles` | Quản lý hồ sơ công ty (sửa = tạo phiên bản mới, xem lịch sử) |
| `/Admin/DocumentTemplates` | Danh sách mẫu, sửa cấu hình section, clone mẫu |
| `/Documents/Attach` (trong trang Details chứng từ) | Upload/scan đính kèm, đánh dấu "bản ký" |
| `/Archive` | Tra cứu chứng từ theo loại/năm/trạng thái scan, xuất Excel đối chiếu |

## 9. 2.9 — Bán hàng & hóa đơn (phần kế tiếp)

### 9.1 Dữ liệu

- `Customer` (Name, TaxCode, Address, Contact, Email, Phone).
- `SalesOrder` + `SalesOrderLine` (đơn bán: khách hàng, ngày, điều khoản thanh toán, trạng thái).
- `Invoice` + `InvoiceLine`: `InvoiceType` (GTGT/Bán hàng), `FormNumber`, `Symbol`, `Series`, `InvoiceNumber` (liên tục theo series), `InvoiceDate`, snapshot bên bán/bên mua, `PaymentMethod`, `Subtotal`, `TaxRate`, `TaxAmount`, `TotalAmount`, `AmountInWords`.
- Xuất bán sẽ đi qua luồng kho hiện có (phiếu xuất bán tạo giao dịch xuất kho) — tái dùng `InventoryService`.

### 9.2 In hóa đơn

- Clone template chuẩn NĐ 123: thêm `PartyInfoSection` bên mua, `TotalsConfig` bật thuế + tiền bằng chữ, footer mã tra cứu.
- Số hóa đơn **tăng dần liên tục**, không dùng lại, chống trùng bằng unique constraint + transaction.

### 9.3 Ranh giới hóa đơn điện tử

- Doanh nghiệp thật phải phát hành HĐĐT qua nhà cung cấp (Misa/Viettel/VNPT) theo NĐ 123/2020 + TT 78/2021.
- Demo làm **đúng khung dữ liệu + bản in quy cách**; slot "tích hợp e-invoice provider" đặt ở Giai đoạn 4 (cạnh 4.1 REST API). Ghi rõ giới hạn này trong README để tránh hiểu nhầm là tích hợp thật.

## 10. Kiểm thử & bằng chứng

### 10.1 Test 2.8 (~12)

1. `CompanyProfile` versioned: chứng từ ngày X render đúng bản hiệu lực tại ngày X.
2. Sửa thông tin công ty → bản cũ đóng, chứng từ cũ giữ nguyên thông tin.
3. User đổi phòng ban → phiếu cũ giữ đúng phòng ban/chức danh cũ.
4. Template xuất kho vận chuyển nội bộ có đúng 5 khối chữ ký + ô "đóng dấu".
5. Clone template giữ nguyên cấu hình, đổi code/name.
6. Print endpoint trả 200, chứa tên công ty + MST + số phiếu + dòng tổng.
7. Upload scan gắn đúng chứng từ, `IsSignatureScan` lưu đúng.
8. Approve **không có** scan → thành công kèm cờ cảnh báo; approve **có** scan → không cảnh báo.
9. Chặn file sai định dạng/vượt 10 MB.
10. Tra cứu `/Archive` lọc theo loại/năm/trạng thái scan đúng.
11. Render theo `@media print` không chứa layout điều hướng.
12. Regression: các luồng 2.7 (maker-checker, hạn mức) vẫn hoạt động sau khi thêm khung in.

### 10.2 Test 2.9 (~8)

13. Số hóa đơn liên tục theo series, không trùng, không nhảy số.
14. Thuế suất/tiền thuế/tổng thanh toán tính đúng.
15. `AmountInWords` chuyển đúng tiếng Việt (50.000.000 → "Năm mươi triệu đồng...").
16. Snapshot bên bán/bên mua không đổi khi thông tin gốc đổi sau đó.
17. Xuất bán tạo giao dịch kho + giá vốn bình quân đúng (tái dùng 2.4).
18. In hóa đơn GTGT chứa đủ trường pháp lý.
19. Regression: chuỗi DB → view → Power BI vẫn chạy (thêm `vw_DocumentArchive`).

### 10.3 Bằng chứng demo

- Ảnh: trang in phiếu xuất kho vận chuyển nội bộ (so sánh với `hoadonmau.png`), trang quản lý hồ sơ công ty có lịch sử phiên bản, trang mẫu chứng từ + clone, cảnh báo "chưa có scan" khi duyệt, trang lưu trữ tra cứu.
- Video ngắn (nếu có thời gian): in phiếu → ký → scan → duyệt.

### 10.4 Đồng bộ tài liệu

- README: tính năng mới, số test, ảnh, mục hạn chế (chưa có e-invoice thật).
- `docs/ROADMAP.md` đánh dấu ✓; vault ghi D032 (hoàn thành) + index + roadmap cá nhân.

## 11. Effort & thứ tự

| Mục | Nội dung | Effort | Trạng thái |
|---|---|---|---|
| 2.5 | Lô/serial + hạn sử dụng (FEFO) | 6–8 ngày | ⏳ tiếp theo |
| 2.6 | Giá thành đầy đủ | 4–6 ngày | ⏳ |
| **2.8** | **Khung chứng từ in ký & lưu trữ đối chiếu** | **7–9 ngày** | ⏳ đã chốt thiết kế (D031) |
| **2.9** | **Bán hàng & hóa đơn** | **5–7 ngày** | ⏳ |

## 12. Rủi ro & ghi chú

1. **Khổ in A4**: cần test in thật trên Chrome (viewport 794×1123 px tương đương A4 96dpi) trước khi chụp ảnh demo.
2. **Dữ liệu công ty demo** là Vinatex Phú Hưng (không phải Viettel trong mẫu) — mẫu `hoadonmau.png` chỉ để tham khảo bố cục, không đưa vào seed.
3. **Chữ ký số/e-invoice** ngoài phạm vi demo; tránh viết vào README/CV điều chưa làm (nguyên tắc D008).
4. Nếu mở rộng nhiều loại chứng từ khác (biên bản thanh lý, giấy đề nghị mua hàng...), chỉ cần thêm bản ghi `DocumentTemplate` — không sửa code.
