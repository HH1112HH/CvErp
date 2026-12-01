# Lộ trình phát triển — CvErp

Tài liệu này liệt kê các hạng mục phát triển tiếp theo của CvErp sau bản demo hiện tại. Thứ tự ưu tiên dựa trên hai tiêu chí: **giá trị nghiệp vụ** và **khả năng tạo bằng chứng kỹ thuật** (test, CI, số liệu, ảnh demo).

## Nguyên tắc

1. Mỗi hạng mục phải hoàn chỉnh một luồng end-to-end, không làm nửa vời.
2. Chuỗi giá trị hiện có **DB → SQL view → Power BI** phải luôn chạy được sau mỗi thay đổi.
3. Ưu tiên việc trả lời được câu hỏi của nhà tuyển dụng: *hệ thống có đúng nghiệp vụ, có kiểm thử, có khai thác được dữ liệu không?*

## Giai đoạn 1 — Củng cố nền (1–2 tuần)

- [x] Đồng bộ README với seed sợi hiện tại.
- [x] Integration tests: ghi sổ kho, chặn xuất vượt tồn, điều chuyển, luồng lệnh sản xuất, chặn hoàn thành hai lần, hủy chứng từ, BOM snapshot, phân quyền.
- [x] CI GitHub Actions: build + test + chạy 6 view + validate PBIP.
- [x] Script chạy demo một lệnh (SQL + migrate + seed + view + app).
- [x] Script backup/reset database demo.

**Hoàn thành khi:** clone repo mới chạy được trong 5 phút, badge CI xanh, test tự động chạy lại được.

## Giai đoạn 2 — Nghiệp vụ sâu (1–2 tháng)

- [x] Cảnh báo tồn kho tự động: `IHostedService` quét định kỳ, cảnh báo theo tổng tồn toàn hệ thống, lưu thông báo in-app + chuông đọc lại; đồng bộ quy tắc với `vw_InventoryOnHand`.
- [x] Barcode/QR vật tư: dùng `Item.Code` làm payload `CVERP:ITEM:<Code>`, in nhãn QR A4, quét bằng súng USB hoặc camera để thêm dòng trong phiếu nhập/xuất/điều chuyển và cấp phát.
- [x] Nhập liệu Excel hàng loạt: nhập danh mục vật tư (tùy chọn cập nhật mã đã có) và tạo phiếu nhập Nháp từ file `.xlsx`; kiểm tra toàn bộ dòng, báo lỗi theo số dòng Excel.
- [x] Giá vốn bình quân di động theo kho thay cho đơn giá chuẩn khi xuất kho/điều chuyển/cấp phát; `StandardCost` còn là giá tham chiếu/BOM.
- [ ] Quản lý lô/serial và hạn sử dụng (lô bông, lô sợi, hóa chất).
- [ ] Giá thành đầy đủ: nguyên vật liệu + khấu hao + nhân công + chi phí sản xuất chung.
- [ ] Tách bắt buộc người tạo và người duyệt; phê duyệt theo hạn mức giá trị.

## Giai đoạn 3 — Dữ liệu & AI (2–3 tháng)

- [ ] Dự báo sản lượng bằng Python (SARIMA/Prophet), đánh giá MAE/MAPE, ghi kết quả vào bảng để Power BI đọc.
- [ ] Phân tích ABC-XYZ tồn kho, đề xuất reorder point/EOQ.
- [ ] SPC chất lượng: tỷ lệ lỗi theo lô/ca/máy, biểu đồ kiểm soát.
- [ ] OEE thiết bị (nếu có dữ liệu vận hành máy).
- [ ] Chatbot hỏi dữ liệu nội bộ (RAG trên báo cáo/view).

> Không dùng built-in Forecast của Power BI: PBIR không serialize được cấu hình forecast. Mô hình dự báo riêng chạy ngoài và ghi kết quả vào database là hướng thay thế.

## Giai đoạn 4 — Sản phẩm hóa (3–6 tháng)

- [ ] REST API + Swagger/OpenAPI cho tích hợp hệ thống ngoài.
- [ ] Đa ngôn ngữ (vi/en) và đa tiền tệ.
- [ ] Multi-tenant / nhiều chi nhánh.
- [ ] Triển khai cloud (Azure App Service + SQL, hoặc Docker trên VPS).
- [ ] Ứng dụng mobile (MAUI) xem dashboard và duyệt chứng từ.

## Đã cân nhắc và không làm

- Built-in Forecast của Power BI (lý do kỹ thuật ở trên).
- Notebook dự báo rời, không gắn pipeline dữ liệu.
- Mở rộng CRUD lan man ngoài phạm vi kho và sản xuất.
