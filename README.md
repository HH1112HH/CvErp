# CvErp — Mini ERP quản trị kho & sản xuất

> **Bối cảnh ứng tuyển:** Chuyên viên Công nghệ thông tin — Công ty Cổ phần Vinatex Phú Hưng.
>
> Dự án portfolio mô phỏng một hệ thống ERP sản xuất thu nhỏ, lấy cảm hứng từ quy trình quản trị kho – sản xuất của BRAVO nhưng được thiết kế và lập trình hoàn toàn mới.

**ASP.NET Core 10 MVC · EF Core 10 · SQL Server · Bootstrap 5 · Chart.js · PWA**

[![CI](https://github.com/HH1112HH/CvErp/actions/workflows/ci.yml/badge.svg)](https://github.com/HH1112HH/CvErp/actions/workflows/ci.yml)

![Dashboard điều hành](docs/screenshots/02-dashboard.png)

*Ảnh chụp từ bản demo độc lập, không phải hệ thống chính thức của Công ty Cổ phần Vinatex Phú Hưng.*

## Dashboard Power BI — 3 trang

Dashboard dựng bằng PBIP (TMDL + PBIR), kết nối trực tiếp SQL Server `CvErp`: 6 view báo cáo đang dùng trong mô hình (tổng cộng 17 SQL view nghiệp vụ), 2 bảng chiều, 8 quan hệ và 30 measure DAX.

| Trang | Nội dung chính |
|---|---|
| **Sản xuất** | 5 KPI, sản lượng theo tháng, tỷ lệ lỗi theo sản phẩm, kế hoạch vs thực tế, tiến độ lệnh sản xuất |
| **Kho & NVL** | Giá trị tồn, nhập kho, tồn hiện tại, nhập–xuất–tồn, tồn theo kho/nhóm hàng, mặt hàng dưới định mức |
| **Chi phí & Xu hướng** | Định mức/thực tế/chênh lệch, chênh lệch theo sản phẩm, chi phí theo kỳ, ma trận chênh lệch theo trạng thái |

![Dashboard sản xuất](database/powerbi/screenshots/01-san-xuat.png)

![Dashboard kho & NVL](database/powerbi/screenshots/02-kho-nvl.png)

![Dashboard chi phí & xu hướng](database/powerbi/screenshots/03-chi-phi-xu-huong.png)

Mở project: `database/powerbi/CvErp_Dashboard/CvErp_Dashboard.pbip` (Power BI Desktop 2.159+).

## Tổng quan

CvErp tập trung vào hai nghiệp vụ được làm sâu thay vì trải rộng nhiều phân hệ. Giao diện demo mang tên **Vinatex Phú Hưng** để mô phỏng bối cảnh ứng tuyển; đây là sản phẩm độc lập, không phải hệ thống chính thức của công ty:

- **Kho vận:** danh mục vật tư, kho, nhà cung cấp; phiếu nhập – xuất – điều chuyển; sổ cái kho; thẻ kho; cảnh báo tồn thấp.
- **REST API v1:** bearer token, Swagger/OpenAPI, hộp duyệt chứng từ và các thao tác trình/duyệt/ghi sổ dùng chung luật với web (nền cho tích hợp và di động).
- **Hóa đơn điện tử (khung):** gửi qua nhà cung cấp giả lập với hàng đợi, gửi lại idempotent, điều chỉnh/thay thế thay cho hủy (NĐ 70/2025); mặc định vẫn là hóa đơn in giấy mô phỏng.
- **Kiểm kê:** phiếu kiểm kê theo lô nạp tồn sổ tại mốc ngày, đếm thực tế, duyệt chênh lệch theo hạn mức, ghi sổ điều chỉnh kèm lô; kho bị khóa ghi sổ lùi ngày trong lúc chờ duyệt.
- **Mua hàng:** đơn mua lập từ đề xuất ROP, duyệt theo hạn mức, nhận hàng một phần nhiều lần qua phiếu nhập (không nhận vượt); hàng đang đặt được tính vào vị thế tồn để không đề xuất đặt trùng.
- **Sản xuất:** định mức BOM có phiên bản; lệnh sản xuất; nhu cầu vật tư được chốt theo BOM tại thời điểm tạo lệnh; cấp phát vật tư; ghi nhận thành phẩm; phân tích chênh lệch chi phí; nhật ký ca máy và OEE thiết bị (A × P × Q, Pareto dừng máy).
- **Trợ lý hỏi dữ liệu (khung):** hỏi bằng tiếng Việt, hệ thống sinh SQL chỉ đọc trên view báo cáo theo quyền của vai trò; chạy offline bằng bộ câu hỏi mẫu, chưa nạp API LLM.
- **Cảnh báo vận hành:** job nền quét tồn kho định kỳ (dưới định mức, dưới reorder point) và lô sản xuất vượt giới hạn kiểm soát SPC, lưu thông báo in-app; chuông ở góc phải giúp đọc lại cảnh báo đã lỡ tắt.

Điểm cốt lõi của dự án là **tính đúng đắn của luồng chứng từ**: trạng thái rõ ràng, phân quyền theo vai trò, ghi sổ một lần, chống ghi trùng, chặn xuất vượt tồn và lưu vết kiểm toán.

## Ảnh chụp giao diện

<table>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/01-login.png" alt="Đăng nhập" />
      <br /><sub>Đăng nhập và tài khoản demo theo vai trò</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/03-inventory-dashboard.png" alt="Dashboard kho" />
      <br /><sub>Dashboard kho: dòng nhập xuất, cơ cấu tồn, cảnh báo định mức</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/04-production-dashboard.png" alt="Dashboard sản xuất" />
      <br /><sub>Dashboard sản xuất: kế hoạch, sản lượng tốt/lỗi, trạng thái lệnh</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/05-variance-report.png" alt="Báo cáo chênh lệch chi phí" />
      <br /><sub>Chênh lệch chi phí nguyên vật liệu thực tế so với định mức BOM</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/06-stock-documents.png" alt="Danh sách chứng từ kho" />
      <br /><sub>Chứng từ kho với trạng thái duyệt và ghi sổ</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/07-stock-card.png" alt="Thẻ kho" />
      <br /><sub>Thẻ kho: số dư đầu kỳ, nhập xuất và tồn lũy kế</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/08-production-order-detail.png" alt="Chi tiết lệnh sản xuất" />
      <br /><sub>Lệnh sản xuất: nhu cầu, đã cấp, chênh lệch và tiến độ</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/09-material-issue-detail.png" alt="Phiếu cấp phát vật tư" />
      <br /><sub>Phiếu cấp phát đối chiếu với định mức của lệnh</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/11-stock-document-create.png" alt="Lập phiếu nhập kho" />
      <br /><sub>Line editor tự động điền đơn giá chuẩn và tính thành tiền</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/12-production-order-create.png" alt="Tạo lệnh sản xuất" />
      <br /><sub>Xem trước nhu cầu vật tư từ BOM khi lập lệnh</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/10-audit-log.png" alt="Nhật ký thao tác" />
      <br /><sub>Audit log: truy vết người dùng, hành động và đối tượng</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/13-mobile-dashboard.png" alt="Giao diện mobile" />
      <br /><sub>Responsive trên mobile; sidebar dạng drawer</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/14-notifications.png" alt="Chuông thông báo cảnh báo tồn kho" />
      <br /><sub>Chuông ở góc phải: cảnh báo tồn kho còn đọc lại được sau khi tắt</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/15-notification-center.png" alt="Trung tâm thông báo" />
      <br /><sub>Trung tâm thông báo: lọc chưa đọc, đánh dấu đã đọc, quét lại thủ công</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/16-qr-labels.png" alt="Nhãn QR vật tư" />
      <br /><sub>In nhãn QR theo mã vật tư, sẵn sàng dán lên kệ kho</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/17-barcode-scan.png" alt="Quét mã vật tư trong phiếu nhập kho" />
      <br /><sub>Quét QR/mã vạch để thêm dòng ngay trong phiếu nhập/xuất/cấp phát</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/18-excel-import.png" alt="Trang nhập liệu Excel" />
      <br /><sub>Hai luồng nhập Excel: danh mục vật tư và phiếu nhập kho</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/19-excel-import-items.png" alt="Nhập danh mục vật tư từ Excel" />
      <br /><sub>Kiểm tra toàn bộ file trước khi ghi; lỗi báo theo số dòng Excel</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/20-moving-average-issue.png" alt="Giá vốn bình quân di động khi xuất kho" />
      <br /><sub>Phiếu xuất khóa giá vốn bình quân của kho tại thời điểm ghi sổ</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/21-stock-card-average-cost.png" alt="Thẻ kho với giá vốn thực tế" />
      <br /><sub>Thẻ kho lưu đơn giá/giá trị thực tế của từng giao dịch</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/22-approval-limits.png" alt="Trang quản trị hạn mức duyệt" />
      <br /><sub>Hạn mức phê duyệt theo vai trò; 0 = không giới hạn</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/23-maker-checker-warning.png" alt="Cảnh báo maker-checker trên phiếu chờ duyệt" />
      <br /><sub>UI cảnh báo khi người trình duyệt tự mở trang phê duyệt</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/24-self-approval-blocked.png" alt="Server chặn tự phê duyệt" />
      <br /><sub>Server chặn người trình tự duyệt, trạng thái giữ nguyên Chờ duyệt</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/25-approval-limit-exceeded.png" alt="Chặn phê duyệt vượt hạn mức" />
      <br /><sub>Phiếu vượt hạn mức vai trò bị chặn và yêu cầu chuyển cấp cao hơn</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/26-expired-lot-warning.png" alt="Cảnh báo lô quá hạn khi xuất kho" />
      <br /><sub>Lô quá hạn được FEFO chọn trước và hiển thị cảnh báo — vẫn cho xuất theo D029</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/27-fefo-lot-suggestion.png" alt="Gợi ý lô theo FEFO" />
      <br /><sub>Danh sách lô tự chọn theo hạn sử dụng sớm nhất, kèm tồn riêng của từng lô</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/28-document-expired-lot.png" alt="Chứng từ có lô quá hạn" />
      <br /><sub>Chi tiết chứng từ hiển thị số lô, hạn dùng và cảnh báo lô quá hạn</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/29-posted-expired-lot-document.png" alt="Chứng từ đã ghi sổ với lô quá hạn" />
      <br /><sub>Ghi sổ thành công; audit log ghi kèm số lô quá hạn để truy vết</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/30-receipt-lot-entry.png" alt="Nhập số lô và hạn dùng khi nhập kho" />
      <br /><sub>Phiếu nhập: vật tư quản lý lô bắt buộc nhập số lô, hạn dùng tùy chọn</sub>
    </td>
    <td width="50%"></td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/31-production-cost-breakdown.png" alt="Cơ cấu giá thành đầy đủ" />
      <br /><sub>Giá thành thực tế: NVL + nhân công + khấu hao + chi phí chung, kèm giá thành/đơn vị</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/32-production-cost-inprogress.png" alt="Lệnh đang sản xuất có chi phí vận hành" />
      <br /><sub>Lệnh đang sản xuất: chi phí vận hành được cộng dồn trước khi hoàn thành</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/33-cost-entry-modal.png" alt="Ghi nhận chi phí sản xuất" />
      <br /><sub>Ghi nhận nhân công / khấu hao / chi phí chung với gợi ý từ định mức</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/34-production-cost-rates.png" alt="Trang định mức chi phí sản xuất" />
      <br /><sub>Định mức chi phí theo đơn vị sản lượng cho từng loại chi phí</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/35-finished-goods-lot-issue.png" alt="Xuất thành phẩm theo lô FEFO" />
      <br /><sub>Thành phẩm sợi quản lý lô: xuất kho gợi ý lô theo FEFO (tồn đầu kỳ + lô theo lệnh sản xuất)</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/36-posted-expired-lot-warning.png" alt="Cảnh báo lô quá hạn khi ghi sổ" />
      <br /><sub>Ghi sổ xuất lô quá hạn: vẫn cho ghi sổ, cảnh báo + audit ghi lô quá hạn</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/37-company-profile-history.png" alt="Hồ sơ công ty theo phiên bản" />
      <br /><sub>Hồ sơ công ty có lịch sử hiệu lực; in chứng từ lấy đúng phiên bản tại ngày lập</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/38-departments-job-titles.png" alt="Phòng ban và chức danh theo thời gian" />
      <br /><sub>Phòng ban và phân công chức danh có hiệu lực theo ngày; chức danh in trên chứng từ lấy tại ngày lập</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/39-document-template-library.png" alt="Thư viện mẫu chứng từ" />
      <br /><sub>Thư viện mẫu in: mẫu mặc định, số liên, clone và bật/tắt theo loại chứng từ</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/40-document-template-editor.png" alt="Cấu hình 7 section mẫu in" />
      <br /><sub>Cấu hình 7 section bằng JSON: header, bên bán/nhận, căn cứ pháp lý, cột hàng hóa, tổng tiền, chữ ký, chân trang</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/41-document-attachment-panel.png" alt="Đính kèm bản scan chứng từ" />
      <br /><sub>Panel đính kèm trên chứng từ: tải bản scan PDF/JPG/PNG tối đa 10 MB và đánh dấu bản ký tay</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/42-document-scan-uploaded.png" alt="Chứng từ đã có bản scan ký" />
      <br /><sub>Sau khi tải scan: hồ sơ chuyển “Đã có bản scan ký”, tệp tải lại được và audit log ghi nhận</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/43-print-a4-transport.png" alt="In A4 phiếu xuất kho kiêm vận chuyển nội bộ" />
      <br /><sub>In A4 phiếu xuất kho kiêm vận chuyển nội bộ (mẫu 03XKNB0/002): 5 khối chữ ký + ô đóng dấu</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/44-document-archive.png" alt="Lưu trữ đối chiếu chứng từ" />
      <br /><sub>Lưu trữ đối chiếu: lọc loại/năm/trạng thái/bản scan, thống kê hồ sơ và xuất CSV</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/45-sales-order-list.png" alt="Danh sách đơn bán hàng" />
      <br /><sub>Đơn bán hàng: Nháp → Đã xác nhận → Đã xuất hóa đơn; lọc theo khách hàng, trạng thái, thời gian</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/46-sales-order-details.png" alt="Chi tiết đơn bán hàng" />
      <br /><sub>Đơn bán sinh phiếu xuất Nháp để thủ kho duyệt/ghi sổ; lịch sử hóa đơn giữ cả bản đã hủy</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/47-invoice-list.png" alt="Danh sách hóa đơn" />
      <br /><sub>Hóa đơn GTGT/bán hàng: doanh thu, thuế đầu ra, trạng thái hủy và đánh dấu hóa đơn thay thế</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/48-invoice-issue-form.png" alt="Phát hành hóa đơn" />
      <br /><sub>Phát hành hóa đơn từ đơn đã ghi sổ phiếu xuất; số hóa đơn cấp tự động theo series</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/49-invoice-details.png" alt="Chi tiết hóa đơn" />
      <br /><sub>Hóa đơn snapshot bên mua – bên bán; hủy giữ số cũ và phát hành hóa đơn thay thế</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/50-print-invoice-a4.png" alt="In hóa đơn A4" />
      <br /><sub>In A4 3 liên theo mẫu 01GTKT0/001: số 7 chữ số, thuế GTGT và tiền bằng chữ</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/51-customer-list.png" alt="Danh mục khách hàng" />
      <br /><sub>Khách hàng có mã số thuế, người liên hệ; thông tin được snapshot lên hóa đơn tại thời điểm phát hành</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/52-archive-invoices.png" alt="Lưu trữ hóa đơn" />
      <br /><sub>Lưu trữ hóa đơn: lọc loại/năm/trạng thái, đánh dấu thiếu bản scan và mở bản in A4</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/53-print-invoice-cancelled.png" alt="In hóa đơn đã hủy" />
      <br /><sub>Hóa đơn đã hủy in A4 đóng dấu “ĐÃ HỦY” thay vì “BẢN NHÁP”; số hóa đơn vẫn giữ nguyên để đối chiếu</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/54-archive-invoice-scan.png" alt="Lưu trữ hóa đơn có bản scan" />
      <br /><sub>Đính kèm bản scan ký cho hóa đơn; lưu trữ lọc “Đã có scan” đếm đúng hồ sơ hóa đơn</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/55-history-report.png" alt="Báo cáo dữ liệu lịch sử 24 tháng" />
      <br /><sub>Báo cáo lịch sử 24 tháng: độ phủ, sản lượng/lượng bán/doanh thu, chỉ số mùa vụ và xuất CSV</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/56-sales-orders-history.png" alt="Đơn bán lịch sử 24 tháng" />
      <br /><sub>Đơn bán lịch sử trải 24 tháng, sinh từ cùng chuỗi lệnh sản xuất → nhập thành phẩm → xuất bán FEFO</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/57-forecast-report.png" alt="Báo cáo dự báo sản lượng SARIMA có hiệu chỉnh Tết" />
      <br /><sub>Dự báo 6 tháng bằng SARIMA+Tết: KPI WAPE 2,8%, giảm 61% sai số so với seasonal-naive, rolling-origin 4 cửa sổ và độ phủ khoảng 80%; chart thực tế + dự báo, tháng Tết thấp đúng năm</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/58-forecast-accuracy.png" alt="Độ chính xác và khoảng tin cậy dự báo" />
      <br /><sub>Độ chính xác backtest theo sản phẩm: MAE, MAPE, WAPE, MASE, WAPE naive, độ phủ 80%, rolling WAPE min–max và Ljung-Box; khoảng tin cậy theo tháng</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/59-inventory-abc-xyz.png" alt="Báo cáo chính sách tồn kho ABC-XYZ" />
      <br /><sub>ABC-XYZ: Pareto giá trị sử dụng, ma trận 3×3, KPI nhóm A và danh sách vật tư cần đặt hàng với ROP/EOQ</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/60-inventory-policy-table.png" alt="Bảng đề xuất reorder point và EOQ" />
      <br /><sub>Đề xuất theo vật tư: nhu cầu tháng, tồn an toàn, ROP, EOQ, lead time và lượng cần đặt; COT-BR và OIL-SP đang dưới ROP</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/61-quality-spc.png" alt="SPC chất lượng theo lô với giới hạn Laney p′" />
      <br /><sub>SPC theo lô: p-chart Laney p′ từng sản phẩm (σz 16,6–27,3), lô CVCM-30 tháng này vượt UCL 5,85% (điểm đỏ), bảng lô ngoài giới hạn</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/62-quality-alert.png" alt="Cảnh báo lô vượt giới hạn kiểm soát trong trung tâm thông báo" />
      <br /><sub>Job nền tạo cảnh báo chất lượng cho lô 30 ngày gần nhất vượt UCL, cùng cảnh báo tồn thấp và dưới điểm đặt hàng</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/63-oee-report.png" alt="Báo cáo OEE thiết bị" />
      <br /><sub>OEE thiết bị 12 tháng: OEE 81,1% = A 91,7% × P 90,9% × Q 97,3%, xu hướng theo tháng với mốc 85%, OEE theo máy, Pareto giờ dừng máy, so sánh ca (ca 3 thấp nhất)</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/64-machine-log-form.png" alt="Form ghi nhật ký ca máy" />
      <br /><sub>Ghi nhật ký ca: sản lượng, phế phẩm, các lần dừng máy theo nguyên nhân và tính thử A/P/Q/OEE ngay trên form; server chặn số liệu vô lý</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/65-chat-answer.png" alt="Trợ lý hỏi dữ liệu trả lời câu hỏi mẫu" />
      <br /><sub>Trợ lý hỏi dữ liệu (khung 3.5, offline, chưa nạp API LLM): câu hỏi → SQL chỉ đọc trên view ABC-XYZ → 2 vật tư dưới ROP (ảnh chụp trước 3.6; nay hai mã này đã có đơn mua đang về); hiển thị nguồn view, thời gian chạy và SQL đã sinh</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/66-chat-role-denied.png" alt="Câu hỏi ngoài quyền vai trò bị chặn" />
      <br /><sub>Vai trò Sản xuất hỏi về chênh lệch chi phí: cổng an toàn chặn view ngoài quyền, SQL "bị chặn, không chạy"; danh sách bên phải chỉ có 9 view mà vai trò được hỏi</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/67-purchase-orders.png" alt="Danh sách đơn mua hàng" />
      <br /><sub>Đơn mua hàng 3.6: 2 đơn đã duyệt đang về (COT-BR, OIL-SP theo đề xuất ROP) và 1 đơn nháp bao bì; giá trị hàng đang đặt, đơn chờ duyệt, đơn quá ngày dự kiến</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/68-purchase-order-detail.png" alt="Chi tiết đơn mua và tiến độ nhận" />
      <br /><sub>Chi tiết đơn PO-2026-0001: đặt 20.000 kg, phiếu nhập nháp 8.000 kg đang chờ ghi sổ nên còn lại được nhận 12.000 kg; còn phiếu chưa ghi sổ thì không cho Đóng/Hủy đơn</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/69-purchase-receive-form.png" alt="Form nhận hàng theo đơn mua" />
      <br /><sub>Thủ kho nhận hàng theo đơn: kho, vật tư và đơn giá khóa theo đơn, nhập số lô/hạn dùng; không nhận vượt phần còn lại (dung sai 0), phiếu nhập tạo ra vẫn phải trình → duyệt → ghi sổ</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/70-stocktakes.png" alt="Danh sách phiếu kiểm kê" />
      <br /><sub>Kiểm kê 3.7: phiếu KK-2026-0001 kho nguyên liệu xơ đã ghi sổ — 21 dòng vật tư × lô, 2 dòng lệch, giá trị lệch tuyệt đối 12 triệu đ (hạn mức xét theo tổng tuyệt đối, không bù trừ)</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/71-stocktake-detail.png" alt="Chi tiết phiếu kiểm kê theo lô" />
      <br /><sub>Chi tiết phiếu kiểm kê: tồn sổ chốt cuối ngày theo từng lô, đếm thực tế, chênh lệch và đơn giá vốn; nhầm lô COT-BR (lô này −120 kg, lô kia +120 kg) ghi 2 bút toán điều chỉnh kèm lô</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/72-einvoices.png" alt="Theo dõi gửi hóa đơn điện tử" />
      <br /><sub>HĐĐT 4.2 với nhà cung cấp <b>giả lập</b> (chưa kết nối nhà cung cấp thật): 5 hóa đơn gốc + 1 điều chỉnh giảm + 1 thay thế, ký hiệu TT 78 <code>C26TAA</code>, số 8 chữ số; job nền gửi và nhận mã CQT, lọc theo trạng thái, xuất CSV</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/73-einvoice-detail.png" alt="Chi tiết hóa đơn điện tử có điều chỉnh" />
      <br /><sub>Hóa đơn C26TAA-00000002 đã cấp mã CQT, có hóa đơn điều chỉnh giảm 400.000 đ (tiền hàng sau điều chỉnh 7.440.000 đ); không có nút hủy (NĐ 70/2025), đã điều chỉnh nên chỉ tiếp tục điều chỉnh, không thay thế</sub>
    </td>
    <td width="50%"></td>
  </tr>
</table>

## Tính năng chính

### Kho vận

- Danh mục vật tư / thành phẩm, kho, nhà cung cấp; đơn giá chuẩn, tồn tối thiểu, trạng thái hoạt động.
- Phiếu **nhập kho**, **xuất kho**, **điều chuyển** với dòng vật tư động.
- Kiểm tra **tồn khả dụng** theo kho trước khi ghi sổ; chặn xuất vượt tồn.
- Sổ cái kho là nguồn dữ liệu tồn kho duy nhất; mọi báo cáo đều đọc từ đây.
- Bảng tồn kho theo vật tư/kho/nhóm, thẻ kho có số dư đầu kỳ và tồn lũy kế.
- **In nhãn QR** cho vật tư và **quét QR/mã vạch** để thêm dòng khi lập phiếu nhập/xuất/điều chuyển hoặc cấp phát.
- **Nhập Excel** danh mục vật tư và phiếu nhập kho; kiểm tra lỗi từng dòng, file lỗi không ghi gì.
- **Giá vốn bình quân di động từng kho:** nhập kho cập nhật giá vốn; xuất kho, điều chuyển và cấp phát sử dụng giá vốn thực tế tại thời điểm ghi sổ.
- **Phân quyền duyệt:** người duyệt phải khác người trình; phê duyệt theo hạn mức giá trị của vai trò.
- Cảnh báo vật tư dưới định mức tối thiểu **theo tổng tồn toàn hệ thống**, xuất CSV cho các danh sách và báo cáo.
- Cảnh báo tồn kho tự động: job nền quét định kỳ, lưu thông báo in-app; chuông góc phải và trang `/Notifications` để đọc lại.

### Sản xuất

- Định mức **BOM** nhiều dòng, có phiên bản, tỷ lệ hao hụt và đơn giá chuẩn.
- Lệnh sản xuất chụp lại nhu cầu vật tư tại thời điểm tạo lệnh; sửa BOM sau đó không làm thay đổi lệnh đã tạo.
- Theo dõi nhu cầu – đã cấp – chênh lệch – giá trị định mức/thực tế theo từng vật tư.
- Phiếu cấp phát vật tư gắn với lệnh; ghi sổ sẽ trừ tồn và chuyển lệnh sang **Đang sản xuất**.
- Ghi nhận hoàn thành: sản lượng tốt nhập kho thành phẩm, sản lượng lỗi chỉ ghi nhận; đơn giá thành phẩm tính từ chi phí vật tư thực tế.
- Báo cáo chênh lệch chi phí theo lệnh và theo tháng, top vật tư vượt định mức.

### Thông báo & cảnh báo tồn kho

- **Job nền:** `LowStockAlertHostedService` (IHostedService) quét toàn bộ vật tư đang hoạt động sau khi khởi động và lặp lại mỗi 15 phút. Có thể đổi `LowStockAlerts:IntervalMinutes`, `StartupDelaySeconds` hoặc tắt bằng `Enabled=false`.
- **Quy tắc:** cảnh báo khi **tổng tồn trên tất cả kho** của vật tư nhỏ hơn `MinStock`; mỗi vật tư chỉ có một cảnh báo đang mở. Khi tồn đủ, cảnh báo tự đóng nhưng vẫn giữ trong lịch sử.
- **Lưu trữ:** bảng `Notifications` lưu nội dung cảnh báo; bảng `NotificationReads` lưu trạng thái đọc **riêng theo từng người dùng**.
- **Giao diện:** chuông ở góc phải hiển thị số chưa đọc và tự làm mới mỗi phút; trang `/Notifications` lọc Tất cả/Chưa đọc, đánh dấu đã đọc và cho phép quét lại thủ công.
- **Nhất quán báo cáo:** `vw_InventoryOnHand.IsBelowMinStock` dùng cùng quy tắc tổng tồn, khớp dashboard và báo cáo "Vật tư dưới định mức".

### Nhãn QR & quét mã vật tư

- **Định danh:** dùng chính `Item.Code` làm mã; QR chứa payload `CVERP:ITEM:<Mã vật tư>`. Endpoint tra mã chấp nhận cả payload QR lẫn mã gõ tay.
- **In nhãn:** trang `/Items/Labels` in theo một mã hoặc theo bộ lọc hiện tại, 1–10 nhãn/mã, khổ A4 3 cột; mỗi nhãn có QR, mã, tên, ĐVT và nhóm.
- **Quét khi lập chứng từ:** ô **Quét mã vật tư** ở đầu bảng dòng của phiếu nhập/xuất/điều chuyển và phiếu cấp phát. Súng quét USB hoạt động như bàn phím; camera dùng `BarcodeDetector` trên Chrome/Edge/Android (cần HTTPS hoặc localhost), có ô nhập mã dự phòng.
- **Tra cứu:** `/Stock/ResolveBarcode` trả vật tư, tồn tổng và tồn theo từng kho; vật tư ngừng hoạt động sẽ không quét được.
- **Không có schema mới:** dùng mã vật tư sẵn có để nhãn in ra luôn khớp chứng từ và sổ cái kho.

### Nhập liệu Excel hàng loạt

- **Hai luồng độc lập tại `/Imports`:** nhập danh mục vật tư và nhập phiếu nhập kho từ file `.xlsx`.
- **File mẫu:** tải trực tiếp từ ứng dụng, có sheet `HuongDan`; mỗi dòng là một bản ghi.
- **Kiểm tra trước khi ghi:** đọc toàn bộ file, validate từng dòng và chỉ ghi khi không còn lỗi. File có lỗi sẽ báo theo **số dòng Excel** và không tạo bản ghi/chứng từ nào.
- **Danh mục vật tư:** bắt buộc Mã/Tên/ĐVT; chặn mã trùng trong file hoặc đã tồn tại; tùy chọn *Cập nhật vật tư đã tồn tại* để cập nhật thông tin thay vì báo lỗi.
- **Phiếu nhập kho:** chọn ngày, kho, nhà cung cấp; kiểm tra mã vật tư tồn tại/đang hoạt động, số lượng > 0, đơn giá không âm, không lặp mã + số lô. Đơn giá trống dùng đơn giá chuẩn. Vật tư quản lý lô bắt buộc nhập **Số lô**, có thể kèm **Hạn dùng** (`dd/MM/yyyy`). Phiếu tạo ở trạng thái **Nháp** để tiếp tục trình duyệt/ghi sổ.
- **Giới hạn:** 5 MB và 500 dòng/lần; chỉ hỗ trợ `.xlsx`, dùng ClosedXML.

### Giá vốn bình quân di động

- **Công thức:** giá vốn bình quân của từng kho = `tổng giá trị sổ cái / tổng số lượng còn lại`; tính từ `InventoryTransactions`, không cần bảng tồn kho riêng.
- **Nhập kho:** dùng đơn giá trên phiếu nhập (hoặc đơn giá chuẩn nếu để trống); sau khi ghi sổ, giá vốn bình quân của kho tự cập nhật.
- **Xuất kho / điều chuyển / cấp phát:** server tính lại giá vốn bình quân tại thời điểm ghi sổ, không tin đơn giá đã lưu trên phiếu nháp. Điều chuyển giữ nguyên giá vốn kho nguồn; kho nhận tính lại bình quân từ giá trị nhận.
- **Giao diện:** cột **Giá vốn BQ** trên phiếu xuất/điều chuyển/cấp phát được khóa và tự điền theo kho đã chọn; phiếu nhập vẫn cho nhập đơn giá.
- **Báo cáo:** thẻ kho, tồn kho và Power BI đọc `UnitCost`/`Amount` thực tế trong sổ cái; `StandardCost` chỉ còn là giá tham chiếu cho BOM/định mức và giá nhập mặc định.
- **Không migration:** giá vốn suy ra từ sổ cái và được chốt vào từng giao dịch khi ghi sổ.

### Quản lý lô & hạn sử dụng (FEFO)

- **Bật theo vật tư:** `Item.IsLotTracked`; bảng `ItemLots` lưu số lô, ngày sản xuất, hạn sử dụng, nhà cung cấp và ngày nhận. Lô gắn vào dòng chứng từ và sổ cái (`LotId`).
- **Nhập kho:** vật tư quản lý lô bắt buộc nhập số lô; hạn dùng có thể để trống. File Excel phiếu nhập có thêm cột **Số lô**, **Hạn dùng**; dòng thiếu lô bị báo lỗi theo số dòng.
- **Xuất kho / điều chuyển / cấp phát:** UI tải danh sách lô còn tồn trong kho, **tự chọn lô FEFO** (hạn sử dụng sớm nhất trước, lô không hạn xếp cuối). Server chặn nếu số lượng vượt tồn **của riêng lô**, kể cả khi tổng tồn vật tư còn đủ.
- **Lô quá hạn:** hiển thị cảnh báo đỏ và **vẫn cho xuất** theo D029; audit log ghi kèm số lô/hạn dùng để truy vết.
- **Điều chuyển:** giữ nguyên lô ở cả kho xuất và kho nhận; **giá vốn vẫn bình quân di động theo kho** (D028), lô chỉ phục vụ truy xuất và hạn dùng.
- **Báo cáo:** view `vw_LotExpiry` trả tồn theo lô, số ngày đến hạn, cờ `IsExpired`/`IsExpiringSoon` cho Power BI.

### Giá thành đầy đủ (NVL + vận hành)

- **4 cấu phần giá thành:** nguyên vật liệu trực tiếp (từ phiếu cấp phát đã ghi sổ) + nhân công trực tiếp + khấu hao máy + chi phí sản xuất chung.
- **Ghi nhận chi phí:** trên trang chi tiết lệnh (Administrator/Production), chọn loại chi phí, số tiền, ngày phát sinh và ghi chú; chỉ cho phép khi lệnh **Đã duyệt** hoặc **Đang sản xuất**. Lệnh đã hoàn thành/hủy bị khóa chi phí.
- **Định mức gợi ý:** bảng `ProductionCostRates` cấu hình đ/đơn vị cho 3 loại chi phí; trang `/ProductionOrders/CostRates` (Administrator/Manager) cho sửa định mức. UI hiển thị gợi ý = định mức × số lượng kế hoạch.
- **Hoàn thành lệnh:** server cộng dồn NVL + 3 loại chi phí, chốt `ProductionOutput.TotalCost` và `UnitCost`, ghi cùng giá trị vào sổ cái kho thành phẩm; lưu `ProductionOrder.ActualTotalCost` làm ảnh chụp giá thành.
- **Báo cáo:** view `vw_ProductionCost` trả chi tiết từng cấu phần, tổng giá thành và giá thành/đơn vị cho Power BI; audit log ghi từng lần ghi nhận/xóa chi phí và giá thành khi hoàn thành.

### Phân quyền duyệt: maker ≠ checker + hạn mức giá trị

- **Maker ≠ checker:** người phê duyệt phải khác người trình duyệt — áp dụng cho phiếu nhập/xuất/điều chuyển, phiếu cấp phát và lệnh sản xuất. UI hiện cảnh báo khi người trình duyệt tự bấm "Phê duyệt"; server luôn chặn kèm lý do.
- **Hạn mức theo vai trò:** bảng `ApprovalLimits` quy định giá trị tối đa mỗi vai trò được duyệt; `0` = không giới hạn (Administrator). Chứng từ vượt hạn mức bị chặn và yêu cầu chuyển cấp cao hơn.
- **Quản trị:** trang `/Users/ApprovalLimits` (chỉ Administrator) cho phép sửa hạn mức từng vai trò, có ghi nhật ký thao tác.
- **An toàn:** Submit/Approve chạy trong transaction; xử lý trùng (double-click, hai người duyệt cùng lúc) bị chặn bằng `rowversion`.
- **Kiểm tra giá trị cho lệnh sản xuất:** dùng `StandardMaterialCost` (chi phí định mức NVL); phiếu kho và cấp phát dùng `TotalAmount`.

### Chứng từ in ký & lưu trữ đối chiếu

- **Hồ sơ công ty theo phiên bản:** bảng `CompanyProfiles` chỉ cho phép nối tiếp thời gian — tạo phiên bản mới sẽ đóng phiên bản đang hiệu lực đúng ngày bắt đầu; không sửa lùi lịch sử. Khi in, hệ thống chọn đúng hồ sơ có hiệu lực tại **ngày lập chứng từ**, nên bản in lại của chứng từ cũ vẫn đúng pháp nhân/đại diện tại thời điểm đó.
- **Phòng ban & chức danh theo thời gian:** `Departments` + `UserDepartments` lưu khoảng hiệu lực; chức danh in trên chứng từ được resolve tại ngày lập. Phân công mới tự đóng phân công cũ; chặn lùi ngày để lịch sử không chồng lấn.
- **Thư viện mẫu in:** `DocumentTemplates` lưu 7 section dạng JSON — header, bên bán/nhận, căn cứ pháp lý, cột bảng hàng hóa, tổng tiền/thuế/bằng chữ, khối chữ ký và chân trang. Mẫu có số liên, bật/tắt, đặt mặc định theo loại và **clone** để tạo biến thể; mọi thay đổi đều ghi audit log.
- **In A4:** `/Print/StockDocument/{id}`, `/Print/MaterialIssue/{id}`, `/Print/ProductionOrder/{id}` render bằng layout in riêng + `print.css` (`@page A4`, toolbar ẩn khi in), hỗ trợ chọn mẫu, watermark **BẢN NHÁP** cho bản nháp và **ĐÃ HỦY** cho chứng từ/hóa đơn đã hủy, in nhiều liên. Mẫu `STOCK_OUT_TRANSPORT` bám sát phiếu xuất kho kiêm vận chuyển nội bộ 03XKNB0/002 với 5 khối chữ ký và ô đóng dấu.
- **Bản scan ký:** tệp đính kèm lưu **ngoài `wwwroot`** (mặc định `App_Data/attachments`), chỉ nhận PDF/JPG/PNG ≤ 10 MB; tải xuống qua controller có xác thực. Đánh dấu “Bản scan đã ký” để hồ sơ đủ điều kiện đối chiếu; bản ghi có thể xóa bởi Administrator.
- **Cảnh báo thiếu scan:** khi phê duyệt chứng từ chưa có bản scan ký, hệ thống **vẫn cho duyệt** nhưng trả cảnh báo và hiển thị banner nhắc hoàn tất hồ sơ giấy (D031).
- **Lưu trữ đối chiếu:** `/Archive` tổng hợp chứng từ kho, phiếu cấp phát, lệnh sản xuất, đơn bán và hóa đơn; lọc theo loại/năm/trạng thái/có-scan/từ khóa, thống kê số hồ sơ + tổng giá trị và xuất CSV. View `vw_DocumentArchive` cung cấp cùng bộ dữ liệu cho Power BI.

### Bán hàng & hóa đơn

- **Khách hàng:** danh mục `Customers` có mã, MST, địa chỉ, người liên hệ, điện thoại, email và trạng thái giao dịch; khách ngừng giao dịch không chọn được trong đơn mới.
- **Đơn bán thành phẩm:** `SalesOrders` + dòng hàng, thuế GTGT, hình thức thanh toán và kho xuất. Luồng `Nháp → Đã xác nhận → Đã xuất hóa đơn`; chỉ đơn Nháp được sửa.
- **Sinh phiếu xuất kho:** xác nhận đơn sinh **phiếu xuất Nháp** để đi qua đúng luồng maker–checker của 2.7; hàng quản lý lô được phân bổ **FEFO** tự động, thiếu tồn lô thì để dòng trống cho thủ kho bổ sung. Phiếu cũ bị hủy có thể tạo lại khi đơn chưa xuất hóa đơn.
- **Chặn hủy sai:** không hủy đơn khi phiếu xuất đã ghi sổ; chưa có luồng trả hàng bán, hàng trả về tạm lập phiếu nhập kho riêng. Hủy đơn sẽ hủy phiếu xuất Nháp/Chờ duyệt/Đã duyệt đi kèm.
- **Hóa đơn GTGT/bán hàng:** `Invoices` + dòng hàng snapshot mã/tên/ĐVT/đơn giá; loại GTGT (có thuế) hoặc bán hàng trực tiếp (thuế 0).
- **Cấp số liên tục:** `NumberSequences` cấp số nguyên theo **series + năm** trong transaction; số in 7 chữ số (`0000001`), unique theo series. Số của hóa đơn hủy **không dùng lại**.
- **Hóa đơn thay thế:** hủy hóa đơn giữ nguyên số và mở lại đơn; hóa đơn mới tham chiếu `ReplacesInvoiceId`. Unique index có lọc đảm bảo mỗi đơn chỉ có tối đa một hóa đơn đang hiệu lực.
- **Snapshot pháp lý:** bên bán lấy từ `CompanyProfiles` hiệu lực tại ngày hóa đơn; bên mua lấy từ khách hàng tại thời điểm phát hành. Sửa danh mục/hồ sơ sau đó không làm thay đổi bản in hóa đơn cũ.
- **In đúng quy cách:** dùng mẫu `INVOICE_VAT` (01GTKT0/001, ký hiệu AA/26E) và `INVOICE_SALES` (02GTTT0/001, BA/26E) trong thư viện mẫu; in A4 3 liên, có số hóa đơn, thuế suất, tổng thanh toán và tiền bằng chữ theo Nghị định 123/2020/NĐ-CP.
- **Phân quyền:** vai trò `Sales` lập khách hàng/đơn bán/phát hành hóa đơn; hủy hóa đơn chỉ Administrator/Manager. E-invoice qua nhà cung cấp để Giai đoạn 4, không mock tích hợp thật.
- **Báo cáo:** `vw_SalesRevenue` tổng hợp doanh thu, thuế và số hóa đơn hủy theo tháng/series; `vw_DocumentArchive` bổ sung đơn bán và hóa đơn cho đối chiếu.

### Dữ liệu lịch sử & dự báo

- **24 tháng lịch sử theo mùa vụ:** seeder sinh chuỗi nhập NVL → cấp phát → nhập thành phẩm → xuất bán → hóa đơn cho 24 tháng hoàn chỉnh; cao điểm tháng 3–4 và 9–11, giữa hè thấp, và **tháng Tết thấp theo ngày Tết thực tế** (tháng 1 hoặc 2 tùy năm), tháng sau hồi phục một phần.
- **Backfill database cũ:** nếu database demo mới chỉ có 12 tháng, ứng dụng tự bổ sung phần thiếu trong một transaction; bổ sung cả doanh số cho các tháng cũ chưa có đơn bán. Chạy lại không nhân đôi dữ liệu vì kiểm tra độ phủ theo tháng.
- **Sổ cái nhất quán:** mọi giao dịch lịch sử đều có lô FEFO, giá vốn xuất bán lấy theo giá thành thực tế của lô sản xuất (không dùng `StandardCost`), nên tồn kho không âm cả về số lượng lẫn giá trị.
- **Báo cáo:** `/Reports/History` hiển thị độ phủ, sản lượng/lượng bán/doanh thu 24 tháng, chỉ số mùa vụ và xuất CSV. View `vw_SalesDemandMonthly` cung cấp chuỗi nhu cầu bán theo tháng/sản phẩm cho Power BI; mô hình 3.1 dự báo **sản lượng** từ `vw_OutputMonthly`, chưa dùng chuỗi nhu cầu bán.
- **Kiểm thử:** 7 test mới kiểm tra độ phủ ≥ 24 tháng, biên độ mùa vụ, tồn không âm, số hóa đơn liên tục theo series, backfill idempotent, **backfill bổ sung doanh số cho database thiếu bán hàng** và trang báo cáo/CSV.

### Dự báo sản lượng (3.1)

- **Pipeline SARIMA:** `analytics/forecast.py` đọc 24 tháng từ `vw_OutputMonthly`, tách yếu tố Tết theo ngày Tết thực tế, backtest holdout 6 tháng, fit `SARIMA(0,1,1)(0,1,1,12)+Tết` và dự báo 6 tháng (đã áp lại hệ số Tết) kèm khoảng tin cậy 80%. Có fallback seasonal-naive khi chuỗi quá ngắn/không hội tụ.
- **Đánh giá mở rộng (D048):** cùng holdout, so với **baseline seasonal-naive** (cùng tháng năm trước, đã hiệu chỉnh Tết); báo **WAPE** (Σ|sai số| / Σ thực tế — có trọng số theo sản lượng, bổ sung cho MAPE trung bình cộng) và **MASE** (< 1 là tốt hơn naive); **độ phủ khoảng 80%** (tỷ lệ tháng holdout có thực tế nằm trong dải); **rolling-origin backtest** cửa sổ mở rộng (fit lại ở 4 điểm cắt 18→21 tháng, mỗi cửa sổ dự báo 6→3 tháng) để thấy sai số dao động; **Ljung-Box** trên phần dư của mô hình fit toàn chuỗi. Chỉ số theo sản phẩm lưu ở bảng `ForecastAccuracies`, chỉ số gộp có trọng số lưu trên `ForecastRuns`.
- **Kết quả:** ghi `ForecastRuns`/`ForecastResults` (model, MAE/MAPE/RMSE, khoảng tin cậy từng tháng). MAPE holdout trên dữ liệu demo **~2,8%**, MAE ~3.198 kg/sản phẩm (trung bình cộng 5 sản phẩm, không trọng số); **WAPE gộp 2,79% so với 7,18% của seasonal-naive** (giảm ~61% sai số), MASE 0,28; rolling-origin 4 cửa sổ WAPE 3,56% (2,79–4,72%) so với naive 6,89%; độ phủ khoảng 80% đạt 73,3% (22/30 tháng — dải hơi hẹp); Ljung-Box p > 0,05 ở cả 5 sản phẩm.
- **Báo cáo:** `/Reports/Forecast` hiển thị KPI (WAPE, mức giảm sai số so với naive, rolling-origin, độ phủ 80%; lần chạy cũ chưa có đánh giá vẫn hiện MAPE/MAE), chart thực tế + dự báo, bảng theo sản phẩm, bảng độ chính xác (MAE, MAPE, WAPE, MASE, WAPE naive, độ phủ, rolling min–max, Ljung-Box), khoảng tin cậy và xuất CSV kèm các chỉ số này. View `vw_ForecastMonthly` cung cấp lần chạy mới nhất cho Power BI.
- **Kiểm thử:** 4 test C# (trang/CSV, service đọc lần chạy mới nhất, lần chạy cũ không chồng tháng lịch sử, lần chạy có đánh giá mở rộng hiện so sánh naive/rolling/độ phủ + CSV) và 10 test Python (pipeline dữ liệu tổng hợp, tháng thiếu ở giữa được điền, thiếu tháng cuối thì bỏ qua sản phẩm, hệ số Tết theo ngày thực tế, dự báo tháng Tết thấp hơn, hình dạng mùa vụ, WAPE/MASE/độ phủ trên số liệu biết trước, cửa sổ rolling-origin, SARIMA thắng naive trên dữ liệu có xu hướng). CI cài dependencies, chạy dự báo thật trên `CvErp_Test` và kiểm tra 30 dòng / 5 sản phẩm / 6 tháng / MAPE hợp lệ, 5 dòng đánh giá, WAPE ≤ naive và rolling-origin ≥ 3 cửa sổ.

### Chính sách tồn kho ABC-XYZ (3.2)

- **Tham số theo vật tư:** bổ sung `LeadTimeDays`, `OrderingCost`, `HoldingCostRatePct` trong danh mục vật tư; seeder đặt giá trị riêng cho xơ cotton, polyester, bao bì, hóa chất và thành phẩm.
- **ABC:** xếp hạng theo giá trị sử dụng bình quân năm trên 24 tháng (tổng giá trị xuất kho 24 tháng ÷ 2), **Pareto riêng cho NVL và thành phẩm** (D045): giá trị xuất bán thành phẩm đã chứa giá trị NVL, gộp chung sẽ đếm hai lần và đẩy NVL xuống nhóm thấp. A ≤ 80% lũy kế trong loại, B ≤ 95%, C phần còn lại; mã đứng đầu mỗi loại luôn là A (tránh trường hợp một mã chiếm > 80% giá trị của loại bị xếp C). **XYZ:** hệ số biến động CV của nhu cầu xuất kho 24 tháng; X ≤ 25%, Y ≤ 50%, Z > 50% (mã không phát sinh nhu cầu xếp Z). Nhu cầu chỉ lấy **xuất bán (GoodsIssue) và cấp phát sản xuất (ProductionIssue)**; loại điều chuyển nội bộ và điều chỉnh để không thổi phồng CV/ROP.
- **ROP/EOQ:** ROP = nhu cầu/ngày × lead time + z × σ ngày × √lead time, mức phục vụ 98% / 95% / 90% theo A / B / C và **không thấp hơn `MinStock`** đã cấu hình; EOQ = √(2 × nhu cầu năm × chi phí đặt hàng / chi phí lưu kho đơn vị). Với thành phẩm, EOQ là **cỡ lô sản xuất** (chi phí đặt hàng = chi phí chuẩn bị lô, lead time = thời gian sản xuất) và trạng thái dưới ROP là «Cần sản xuất» thay vì «Cần đặt hàng». Khi tồn dưới ROP, lượng đề xuất = max(EOQ, khoảng thiếu) để đưa tồn về ít nhất mức ROP.
- **Báo cáo:** `/Reports/InventoryPolicy` hiển thị KPI theo từng loại (không cộng giá trị NVL với thành phẩm), Pareto giá trị sử dụng có nút chuyển NVL/thành phẩm, ma trận ABC-XYZ 3×3, bảng đề xuất nhóm theo loại vật tư và xuất CSV. View thứ 13 `vw_InventoryAbcXyz` cung cấp cùng dữ liệu cho Power BI. Trang kiểm tra **độ phủ 24 tháng thật** từ sổ cái và có thông báo hướng dẫn nếu view chưa được tạo.
- **Cảnh báo:** job quét tồn kho tạo thêm thông báo **dưới reorder point** (category `ReorderPoint`), liên kết thẳng tới trang chính sách; tự đóng khi tồn được bổ sung. Thành phẩm ghi «đề xuất sản xuất lô», NVL ghi «đề xuất đặt».
- **Dữ liệu demo:** 20 mã = **6 A / 3 B / 11 C** (NVL 3/2/7, thành phẩm 3/1/4); nhóm A chiếm **72,8%** giá trị NVL và **69,5%** giá trị thành phẩm. So với Pareto gộp trước D045: COT-BR lên AX, RECY-F lên BX, TCCD-30 xuống BX, RECY-30 xuống CX. **2 mã dưới ROP theo tồn**: COT-BR (tồn 57.240 kg, ROP 74.695 kg — lên nhóm A nên mức phục vụ 98%) và OIL-SP (tồn 7.659 kg, ROP 12.000 kg theo `MinStock`); từ 3.6 cả hai đã có đơn mua đang về nên trạng thái là «Đang về hàng» và không còn đề xuất đặt thêm.
- **Kiểm thử:** 14 test C# liên quan 3.2/hardening (ROP/EOQ trên dữ liệu xác định, XYZ X/Y/Z + biên CV, safety stock σ > 0, loại điều chuyển, edge case không nhu cầu/tồn âm, view thiếu, coverage, trang + CSV, forecast run rỗng, ROP alert, parity bảng Tết; D045: Pareto riêng từng loại, mã áp đảo loại vẫn là A, thành phẩm dưới ROP đề xuất sản xuất lô); CI kiểm tra 20 dòng, ROP ≥ safety stock và ABC/XYZ hợp lệ.

### SPC chất lượng theo lô (3.3)

- **Phạm vi:** p-chart tỷ lệ lỗi theo lô với `DefectQuantity` hiện có: mỗi lệnh sản xuất hoàn thành = 1 lô, cỡ mẫu n = sản lượng tốt + lỗi (kg), p = lỗi / n. Chưa tách theo ca/máy vì schema chưa có bảng máy, ca, lý do lỗi hay phiếu kiểm tra QC.
- **Phương pháp — Laney p′ (D047):** cỡ lô hàng chục nghìn kg nên σ<sub>p</sub> nhị thức chỉ ~0,05%; trên dữ liệu seed, p-chart cổ điển báo 21–23/24 lô của mỗi sản phẩm là "ngoài kiểm soát" vì biến động thật giữa các lô lớn gấp 16,6–27,3 lần mức nhị thức. View chuẩn hóa z = (p − p̄)/σ<sub>p</sub>, ước lượng σ<sub>z</sub> = MR̄(z)/1,128 rồi đặt UCL/LCL = p̄ ± 3·σ<sub>p</sub>·σ<sub>z</sub> (kẹp trong 0–100%), tính **riêng từng sản phẩm** trên 24 tháng trọn + tháng hiện tại. Cần ≥ 20 lô mới tính giới hạn (Phase I); ít hơn ghi «Chưa đủ lô».
- **Nguồn duy nhất:** view thứ 14 `vw_QualityLotSpc` cấp dữ liệu cho trang `/Reports/Quality` (KPI, p-chart chuyển theo sản phẩm với UCL/LCL bậc thang theo cỡ lô, điểm đỏ là lô ngoài giới hạn, bảng σ<sub>z</sub> theo sản phẩm, bảng lô ngoài giới hạn) + CSV, cho cảnh báo và cho Power BI.
- **Cảnh báo:** job quét thông báo tạo cảnh báo category `Quality` cho lô hoàn thành trong **30 ngày gần nhất** có tỷ lệ lỗi vượt UCL (mỗi lệnh một cảnh báo, liên kết tới trang SPC); cảnh báo tự đóng khi lô ra khỏi cửa sổ hoặc giới hạn tính lại không còn vượt.
- **Dữ liệu demo:** lỗi nền ngẫu nhiên 1–4% sản lượng tốt; seeder thêm **2 lô có nguyên nhân đặc biệt** (ghi chú trên phiếu nhập thành phẩm): RECY-30 cách đây 9 tháng (xơ tái chế nhiễm tạp, 9,9% > UCL 7,2%) và lô CVCM-30 của tháng hiện tại (kim chải thô mòn, 9,1% > UCL 5,8% — hiện trong chuông thông báo). Tỷ lệ lỗi được ghi đè sau khi đã rút số ngẫu nhiên nên mọi dữ liệu seed khác giữ nguyên.
- **Kiểm thử:** 7 test C# (giới hạn Laney khớp tính tham chiếu và chỉ lô bất thường bị đánh dấu; chưa đủ 20 lô, lô n = 0 và lô ngoài cửa sổ; sản phẩm không có lỗi không chia cho 0; seed quá phân tán và chỉ 2 lô bất thường; service nhóm điểm và thứ tự tín hiệu; cảnh báo lô mới vượt UCL đúng một lần, lô cũ không cảnh báo; trang + CSV); CI kiểm tra 5 sản phẩm seed có giới hạn với σ<sub>z</sub> > 1, 0 ≤ LCL ≤ CL ≤ UCL ≤ 100 và có lô vượt UCL.

### OEE thiết bị (3.4)

- **Dữ liệu nguồn (D049):** danh mục máy `Machines` (mã, khu vực, **công suất định mức kg/giờ**), nhật ký ca `MachineShiftLogs` (máy × ngày × ca 1–3, thời gian kế hoạch mặc định 450 phút = ca 480 phút trừ 30 phút nghỉ, sản lượng, phế phẩm, **bản chụp công suất định mức** tại lúc ghi để sửa định mức không làm đổi lịch sử) và `MachineStops` (phút dừng theo 6 nguyên nhân: hỏng máy, đổi mặt hàng/chi số, thiếu nguyên liệu, mất điện, vệ sinh/bảo dưỡng, khác). Ràng buộc DB: một nhật ký/máy/ngày/ca, phế phẩm ≤ sản lượng, phút dừng > 0.
- **Công thức:** Availability = chạy / kế hoạch; Performance = sản lượng / (chạy × định mức); Quality = (sản lượng − phế phẩm) / sản lượng; OEE = A × P × Q. Gộp tháng/máy/ca bằng **tổng thời gian và sản lượng rồi mới chia** (`OeeTotals`), không lấy trung bình các tỷ lệ.
- **Nhập liệu:** `/MachineLogs` (Sản xuất, Quản lý, Admin) ghi một ca với tối đa 5 dòng dừng máy và tính thử A/P/Q/OEE ngay trên form; server chặn trùng máy/ngày/ca, ngày ngoài kỳ ghi sổ đang mở, tổng phút dừng vượt kế hoạch, phế phẩm > sản lượng, máy dừng cả ca mà vẫn có sản lượng và **performance > 110%** (thường do nhập sai sản lượng/định mức); Quản lý/Admin xóa được nhật ký trong kỳ mở; có audit log. `/Machines` quản lý danh mục máy và OEE 30 ngày.
- **Báo cáo:** view thứ 15 `vw_MachineOeeMonthly` (máy × tháng × ca, cột tổng + phút dừng theo nguyên nhân + %) cấp dữ liệu cho `/Reports/Oee`: KPI OEE/A/P/Q kèm 3 nhóm tổn thất (giờ dừng, kg mất do chạy chậm, kg phế phẩm), xu hướng theo tháng với mốc 85%, bảng theo máy (tháng gần nhất, nguyên nhân dừng nhiều nhất), Pareto giờ dừng máy, so sánh ca; lọc 3/6/12/24 tháng và theo máy; xuất CSV.
- **Dữ liệu demo:** 3 tổ máy sợi con (SC-01 dòng CVC, SC-02 dòng TC, SC-03 sợi tái chế); nhật ký ~4.150 ca **suy ra từ sản lượng thật của lệnh sản xuất** (tổng sản lượng từng tháng khớp đúng báo cáo sản xuất; phế phẩm theo tỷ lệ lỗi của tháng nên xấp xỉ SPC, lệch khoảng ±1% do nhiễu từng ca), ngày làm việc thứ 2–6 trừ nghỉ Tết, tháng thấp điểm bớt ca đêm; định mức tính để tháng cao điểm vẫn đủ ca. Seed dùng bộ sinh ngẫu nhiên riêng nên không đổi dữ liệu khác; DB demo cũ được bổ sung khi chưa có nhật ký. Kết quả 12 tháng: **OEE ~81%** (A ~92%, P ~91%, Q ~97,5%); SC-03 thấp nhất do hỏng máy nhiều hơn, ca 3 performance thấp nhất, mất điện tăng vào tháng 5–7.
- **Kiểm thử:** 7 test C# (gộp theo tổng khác trung bình tỷ lệ; view khớp tính tham chiếu theo máy/tháng/ca; service gộp tháng/máy/ca và Pareto; service chặn 8 trường hợp nhập sai và giữ bản chụp định mức; seed khớp sản lượng lệnh sản xuất với OEE hợp lý; trang + CSV; form HTTP tạo máy/nhật ký, trùng mã và phân quyền); CI kiểm tra 3 máy seed, 0 dòng view mâu thuẫn và OEE tổng trong 60–95%.

### Trợ lý hỏi dữ liệu (3.5 — khung, chưa nạp API LLM)

- **Mục tiêu (D050):** người dùng hỏi bằng tiếng Việt, ví dụ "vật tư nào cần đặt hàng?". Hệ thống sinh **một câu SELECT** trên các view báo cáo (17 view từ 3.7), chạy ở chế độ chỉ đọc rồi trả bảng kết quả kèm SQL đã dùng. DoD, kiến trúc và cách đánh giá nằm trong [`docs/PLAN-3.5-TroLyHoiDuLieu.md`](docs/PLAN-3.5-TroLyHoiDuLieu.md).
- **Chưa có API LLM:**
  - Chế độ mặc định `Chatbot:Provider = Template` khớp câu hỏi (đã bỏ dấu) với **10 câu hỏi mẫu** có SQL viết sẵn: tồn dưới định mức, cần đặt hàng theo ROP, lô sắp hết hạn, sản lượng tháng trước, dự báo, lô vượt UCL, OEE theo máy, lệnh chưa hoàn thành, doanh thu, chênh lệch chi phí vật tư.
  - Provider LLM chỉ là điểm cắm `IChatSqlGenerator`, chưa cài đặt. API key sẽ lấy từ biến môi trường, không bao giờ nằm trong `appsettings.json`.
- **An toàn không phụ thuộc LLM.** Mọi SQL, kể cả SQL mẫu, đều qua `SqlSafetyValidator`:
  - Phân tích bằng **parser T-SQL chính thức ScriptDom**, không dùng regex.
  - Chỉ chấp nhận đúng 1 câu SELECT, chỉ đọc view `dbo` trong danh sách trắng và chỉ gọi hàm trong danh sách trắng.
  - Phạm vi CTE xét theo thứ tự như T-SQL.
  - Chặn: INTO, EXEC, OPENROWSET, hàm bảng, `sys`, tên 3–4 phần, biến, hint, `FOR XML`, hàm metadata (`OBJECT_DEFINITION`, `SUSER_SNAME`…).
- **Phân quyền theo vai trò:** view giá thành, chênh lệch chi phí và lưu trữ chứng từ chỉ dành cho Quản lý/Admin; doanh thu dành cho Bán hàng. Câu hỏi ngoài quyền bị chặn và hiển thị SQL "bị chặn, không chạy".
- **Thực thi:**
  - Transaction luôn rollback; timeout 10 giây.
  - Tối đa 200 dòng; ô dài quá 1.000 ký tự bị cắt.
  - Tối đa 4 truy vấn đồng thời, 2 truy vấn mỗi người; 20 câu/phút/người.
  - Script tùy chọn `database/chat/01_readonly_login.sql` tạo login chỉ có `SELECT` trên 17 view; **provider LLM bắt buộc dùng login này**.
  - Mọi lượt hỏi ghi audit `CHAT_*` (câu hỏi, view, số dòng); không ghi dữ liệu kết quả.
- **Kiểm thử:** 42 test C#.
  - 30 ca tấn công validator, trong đó có các ca bypass CTE do security review tìm ra.
  - Phân quyền catalog; khớp câu mẫu không dấu.
  - Bộ đánh giá: 10 câu mẫu chạy được và có audit.
  - Service: chặn theo vai trò, giới hạn dòng/ô, SQL "LLM giả" đọc bảng gốc bị chặn, LLM thiếu login chỉ đọc bị từ chối.
  - Cổng đồng thời theo người; prompt chỉ mô tả view được phép; trang `/Chat` qua HTTP. Tổng bộ test C#: **218**.

### Đơn mua hàng (3.6)

- **Mục tiêu (D053):** khép kín luồng **đề xuất ROP → đơn mua → nhận hàng nhiều lần → nhập kho**. Kế hoạch và rà soát logic (D055) trong [`docs/PLAN-MuaHang-KiemKe.md`](docs/PLAN-MuaHang-KiemKe.md).
- **Luồng:** số `PO-{năm}-{seq}`; Nháp → Chờ duyệt → Đã duyệt → Đang nhận hàng → Đã nhận đủ, hoặc Đóng (bỏ phần còn lại) / Hủy (khi chưa nhận). Chỉ đặt mua nguyên vật liệu; thành phẩm bổ sung bằng lệnh sản xuất. Phân quyền: Mua hàng/Quản lý lập và trình, Quản lý/Quản trị duyệt, Thủ kho nhận hàng.
- **Hạn mức duyệt:** người duyệt khác người lập và người trình; giá trị xét hạn mức = Σ số lượng × **max(giá mua trên đơn, giá vốn bình quân kho nhận / giá chuẩn)** nên đơn giá thấp bất thường không lách được hạn mức.
- **Nhận hàng:** mỗi lần nhận sinh **phiếu nhập kho Nháp** khóa kho, nhà cung cấp, vật tư và đơn giá theo đơn; lô mới gắn nhà cung cấp của đơn, lô đã thuộc nhà cung cấp khác bị chặn. Phiếu vẫn **trình → duyệt → ghi sổ** như phiếu nhập thường; số đã nhận chỉ tăng khi ghi sổ. Form chứng từ thường không sửa được phiếu nhập sinh từ đơn.
- **Không nhận vượt (dung sai 0):** còn lại được nhận = đặt − đã nhận − số trên phiếu nhập liên kết chưa ghi sổ. Kiểm tra lúc lập phiếu, lúc duyệt và lúc ghi sổ dưới khóa dòng đơn mua (`UPDLOCK, HOLDLOCK`), nên hai phiếu nháp song song không thể cùng nhận hết phần còn lại; DB còn có check constraint `ReceivedQuantity <= Quantity`. Còn phiếu chưa ghi sổ thì không Đóng/Hủy được đơn.
- **Hàng đang đặt:** `vw_InventoryAbcXyz` thêm `OnOrderQuantity` và `InventoryPosition` = tồn + phần chưa nhận của đơn đã duyệt/đang nhận; ROP, lượng đề xuất, trạng thái («Đang về hàng») và cảnh báo ROP so với vị thế tồn, nên đặt xong không bị đề xuất/cảnh báo đặt trùng. Trang chính sách tồn kho có nút **Tạo đơn mua** trên dòng NVL dưới ROP (điền sẵn vật tư, lượng đề xuất, nhà cung cấp mặc định `Item.DefaultSupplierId` hoặc nhà cung cấp lần nhập gần nhất).
- **Báo cáo:** `/PurchaseOrders` lọc theo nhà cung cấp/trạng thái/ngày, xuất CSV; view thứ 16 `vw_PurchaseOrderStatus` (số đặt/đã nhận/còn mở, % nhận, quá hạn) cho Power BI và trợ lý hỏi dữ liệu.
- **Dữ liệu demo:** 2 đơn đã duyệt chưa nhận cho COT-BR (20.000 kg) và OIL-SP (5.000 kg), ngày đặt là hôm nay nên tồn kho, ABC-XYZ và dự báo giữ nguyên; hai mã này chuyển từ «Cần đặt hàng» sang «Đang về hàng» (D055). Thêm 1 đơn nháp bao bì.
- **Kiểm thử:** 14 test C# `PurchaseOrderTests` (số đơn, validate, maker-checker, hạn mức theo giá vốn, nhận một phần → đủ, phiếu nháp trừ phần còn lại, sửa thẳng DB bị chặn lúc duyệt/ghi sổ, đóng/hủy, lô theo nhà cung cấp, hàng đang đặt đóng cảnh báo ROP, điền sẵn từ ROP, trang + phân quyền); CI kiểm tra view 16.

### Kiểm kê kho theo lô (3.7)

- **Mục tiêu (D054):** đối chiếu tồn thực tế với sổ cái **theo từng lô** và ghi sổ chênh lệch có kiểm soát. Kế hoạch và rà soát (D055) trong [`docs/PLAN-MuaHang-KiemKe.md`](docs/PLAN-MuaHang-KiemKe.md).
- **Lập phiếu:** thủ kho chọn kho và ngày kiểm kê; hệ thống nạp **tồn sổ cuối ngày** theo (vật tư, lô) từ `InventoryTransactions` — chỉ dòng có tồn ≠ 0, vật tư không quản lý lô gộp một dòng. Số `KK-{năm}-{seq}`; mỗi kho chỉ một phiếu chưa ghi sổ (unique filtered index), tối đa 3.000 dòng/phiếu.
- **Đếm → trình → duyệt → ghi sổ:** nhập số đếm từng dòng (≥ 0, chênh lệch do server tính), trình khi đủ mọi dòng. Lúc trình, tồn sổ được đồng bộ lại; lô mới phát sinh đến mốc được thêm vào phiếu để đếm tiếp. Quản lý duyệt (khác người lập/trình), hạn mức theo **Σ |chênh lệch| × giá vốn bình quân** — nhầm lô +120/−120 vẫn tính 240 kg. Thủ kho ghi sổ.
- **Khóa sổ theo mốc:** khi phiếu Chờ duyệt/Đã duyệt, kho không ghi sổ được chứng từ kho, điều chuyển vào kho, cấp phát hay nhập thành phẩm có ngày ≤ mốc kiểm kê (chứng từ sau mốc vẫn ghi bình thường); hủy hoặc ghi sổ phiếu thì mở lại.
- **Ghi sổ:** tính lại tồn sổ tại mốc và định giá lại theo giá vốn bình quân (giá trị tăng thì kiểm lại hạn mức người đã duyệt), phần giảm phải đủ tồn **mọi ngày từ mốc đến nay** cả theo vật tư lẫn từng lô, rồi sinh `AdjustmentIn/Out` kèm lô, ngày chứng từ = ngày kiểm kê. Mọi bước đếm/trình/duyệt/ghi sổ/hủy khóa dòng phiếu (`UPDLOCK`) nên không lưu số đếm vào phiếu vừa được trình ở phiên khác.
- **Báo cáo:** `/Stocktakes` lọc kho/trạng thái/ngày, xuất CSV; view thứ 17 `vw_StocktakeSummary` (tháng × kho: số phiếu, dòng lệch, tăng/giảm theo số lượng và giá trị, tỷ lệ dòng khớp) cho Power BI và trợ lý hỏi dữ liệu.
- **Dữ liệu demo:** không seed phiếu kiểm kê để giữ nguyên số liệu lịch sử; ảnh 70–71 chụp từ một phiếu lập trên giao diện (nhầm lô COT-BR, ròng 0).
- **Kiểm thử:** 11 test C# `StocktakeTests` (tồn sổ theo lô tại mốc, chặn phiếu trùng/kho rỗng/ngày tương lai, đếm và trình, maker-checker + hạn mức tuyệt đối, bút toán kèm lô + view 17, đồng bộ lô mới lúc trình, tính lại tồn sổ lúc ghi sổ, khóa sổ chứng từ lùi ngày và điều chuyển vào kho, chặn giảm khi tồn đã xuất sau mốc, trang + phân quyền); CI đối chiếu bút toán với view.

### Hóa đơn điện tử — khung adapter + nhà cung cấp giả lập (4.2)

- **Mục tiêu (D056):** chuẩn bị luồng hóa đơn điện tử theo NĐ 123/2020 (sửa đổi bởi NĐ 70/2025) và TT 78/2021 mà **không cần tài khoản nhà cung cấp, không gọi dịch vụ trả phí** (D051). Giống khung trợ lý 3.5: có điểm cắm `IEInvoiceProvider` và một nhà cung cấp **giả lập** tất định; nhà cung cấp thật (Misa/Viettel/VNPT) sau này chỉ cần cài đặt interface, khóa API lấy từ biến môi trường/user-secrets. Kế hoạch và rà soát (D055): [`docs/PLAN-4.2-HoaDonDienTu.md`](docs/PLAN-4.2-HoaDonDienTu.md).
- **Chế độ:** `EInvoice:Provider = None` (mặc định) giữ nguyên hóa đơn in giấy mô phỏng 2.9 (ký hiệu `AA/26E`, 7 chữ số, cho hủy); `Mock` bật HĐĐT: mẫu số `1`/`2`, ký hiệu TT 78 `C26TAA`/`C26TBA` đổi theo năm, số 8 chữ số. Tên nhà cung cấp khác báo "chưa được cài đặt".
- **Gửi an toàn:** phát hành chỉ lưu hóa đơn trạng thái **Chờ gửi** với `TransactionId` (khóa idempotency), **không gọi nhà cung cấp trong transaction**. Job nền (mỗi 30 giây) và nút "Gửi ngay" nhận việc bằng RowVersion; hóa đơn từng gửi thì **tra trạng thái theo `TransactionId` trước khi gửi lại** nên timeout sau khi nhà cung cấp đã nhận không sinh hóa đơn trùng. Lỗi tạm thời gửi lại sau 1 → 5 → 15 phút, quá `MaxAttempts` thì "Gửi lỗi" + thông báo chuông; "Đang chờ cấp mã" được tra lại sau. Ký và gửi chậm nhất **01 ngày làm việc** sau ngày lập, quá hạn bị từ chối (chưa tính ngày lễ).
- **Không hủy HĐĐT (NĐ 70/2025):** hóa đơn đã được cấp mã sửa sai bằng **hóa đơn thay thế** (lập lại toàn bộ, mỗi hóa đơn gốc chỉ thay thế một lần — unique filtered index) hoặc **hóa đơn điều chỉnh tăng/giảm** (chỉ phần chênh lệch, tổng sau điều chỉnh không âm). Hóa đơn bị nhà cung cấp/CQT **từ chối** giữ số, không gửi lại; đơn bán mở lại để lập hóa đơn mới.
- **Báo cáo:** trang `/EInvoices` theo dõi hàng đợi (đếm theo trạng thái, lần gửi, lỗi gần nhất, mã CQT), "Gửi các hóa đơn đến hạn", xuất CSV. `vw_SalesRevenue`/`vw_SalesDemandMonthly` trừ điều chỉnh giảm, bỏ hóa đơn bị từ chối và hóa đơn gốc đã bị thay thế; ở chế độ None số liệu không đổi.
- **Giả lập:** `MockEInvoiceProvider` lưu trong bộ nhớ, cấp mã CQT giả 34 ký tự, từ chối MST người mua sai định dạng; test đặt kịch bản cho từng giao dịch: timeout sau khi đã nhận, lỗi mạng, trả mã chậm.
- **Kiểm thử:** 13 test C# `EInvoiceTests` (xếp hàng không gọi nhà cung cấp, chặn phát hành quá hạn ký, cấp mã + audit, timeout không gửi trùng, trả mã chậm, từ chối → lập hóa đơn mới, backoff → gửi lỗi → gửi lại, hạn ký 1 ngày làm việc, không hủy HĐĐT nhưng None vẫn hủy, thay thế một lần (chặn khi đã có điều chỉnh), điều chỉnh không âm + view doanh thu, nhà cung cấp chưa cài đặt, trang + phân quyền).

### REST API v1 + OpenAPI (4.1)

- **Mục tiêu (D057):** cửa vào cho tích hợp và di động, chạy local, **không viết lại nghiệp vụ**: mọi thao tác trình/duyệt/ghi sổ/hủy gọi đúng service của web nên maker ≠ checker, hạn mức duyệt, kỳ ghi sổ, khóa kiểm kê và audit giống hệt. Mỗi endpoint mang cùng vai trò như action web tương ứng. Kế hoạch: [`docs/PLAN-GiaiDoan4-ConLai.md`](docs/PLAN-GiaiDoan4-ConLai.md).
- **Xác thực:** bearer token của ASP.NET Core Identity (có sẵn trong framework, không tự quản khóa ký). `POST /api/v1/auth/token` → access token 60 phút + refresh token 7 ngày; `POST /api/v1/auth/refresh`; `GET /api/v1/auth/me`. Cùng luật đăng nhập web (tài khoản phải hoạt động, sai 5 lần khóa 5 phút; sai mật khẩu không tiết lộ tài khoản có tồn tại/bị khóa) + giới hạn 10 lần lấy token/phút/IP. **API không nhận cookie web** (không có CSRF); mỗi request kiểm tra lại security stamp và trạng thái tài khoản nên tắt tài khoản, đổi mật khẩu hay **đổi vai trò** (trang Người dùng đổi security stamp) là token cũ mất hiệu lực ngay; lỗi 500 trên `/api` trả ProblemDetails không lộ stack trace.
- **Endpoint:** danh mục (`items`, `warehouses`, `customers`, `suppliers`), tồn theo vật tư × kho (`stock/balances`), chứng từ kho (xem, `submit`/`approve`/`post`/`cancel`), đơn mua (xem kèm tiến độ nhận, `submit`/`approve`/`cancel`), duyệt phiếu cấp phát, lệnh sản xuất, phiếu kiểm kê, **hộp duyệt** `GET /api/v1/approvals` (chứng từ chờ duyệt của 5 loại, đánh dấu chứng từ do chính người gọi lập/trình), `dashboard` KPI và `notifications`.
- **Quy ước:** JSON, enum dạng chuỗi; danh sách `{ items, page, pageSize, totalCount }` (tối đa 100/trang); lỗi theo **ProblemDetails** (401/403/404, 422 vi phạm quy tắc nghiệp vụ kèm thông điệp tiếng Việt, 409 ghi đồng thời); phản hồi `Cache-Control: no-store`.
- **Tài liệu:** OpenAPI tại `/openapi/v1.json`, Swagger UI tại `/swagger` (bật ở Development hoặc `Api:EnableSwagger = true`), có nút Authorize nhập bearer token.
- **Ví dụ:**

  ```powershell
  # Nhập mật khẩu khi được hỏi (tài khoản demo ở mục "Tài khoản demo"); không ghi mật khẩu vào script.
  $body = @{ username = 'manager'; password = (Read-Host 'Mat khau') } | ConvertTo-Json
  $t = Invoke-RestMethod -Method Post http://localhost:5088/api/v1/auth/token -ContentType 'application/json' -Body $body
  Invoke-RestMethod http://localhost:5088/api/v1/approvals -Headers @{ Authorization = "Bearer $($t.accessToken)" }
  ```
- **Ngoài phạm vi v1:** tạo/sửa chứng từ qua API (logic lập phiếu kho còn nằm trong controller web, cần tách service trước), bán hàng/hóa đơn, nhập Excel, in ấn.
- **Kiểm thử:** 13 test C# `ApiTests` (token + me, sai mật khẩu/tài khoản tắt không lộ trạng thái khi sai mật khẩu, đổi vai trò trên trang Người dùng thu hồi token, cookie web bị từ chối, refresh + thu hồi khi đổi security stamp, tắt tài khoản hết hiệu lực ngay, luồng phiếu kho qua API với 403/422 maker ≠ checker và cập nhật tồn, hộp duyệt theo vai trò, đơn mua qua API, phân trang/404, OpenAPI chỉ gồm route `/api/` + bearer).

### App mobile Android + iOS (4.5 — sườn, Flutter)

- **Thư mục:** [`mobile/`](mobile/) — Flutter 3.38 (Dart 3.10), một mã nguồn cho Android và iOS, gọi REST API v1 ở trên (bearer token, tự làm mới khi hết hạn, token lưu Keychain/Keystore, không lưu mật khẩu).
- **Màn hình:** đăng nhập (nhập địa chỉ máy chủ LAN), Tổng quan (KPI tồn kho, tồn theo kho, mã dưới tồn tối thiểu), Hộp duyệt 5 loại chứng từ (chỉ Quản trị/Quản lý; ẩn nút duyệt với chứng từ của chính mình, hiện lỗi 409/422 từ máy chủ), Thông báo (đánh dấu đã đọc).
- **Kiểm thử trên Ubuntu:** `bash mobile/tool/test-ubuntu.sh` (analyze + 43 test unit/widget; `--apk` để build APK). Ubuntu không build được iOS — bản iOS do workflow GitHub Actions **Mobile** build trên runner macOS (miễn phí cho repo công khai): artifact `cverp-ios-simulator-app` (chạy trên iOS Simulator) và `cverp-android-debug-apk`.
- **Chưa có (để Giai đoạn 5):** lập chứng từ từ điện thoại, quét mã vạch bằng camera, thông báo đẩy, chế độ offline, bản iOS ký để cài iPhone thật (cần tài khoản Apple Developer trả phí — ngoài phạm vi D051).

### Phi chức năng

- **Workflow:** Nháp → Chờ duyệt → Đã duyệt → Ghi sổ; hủy trước khi ghi sổ; **người duyệt phải khác người trình và nằm trong hạn mức duyệt của vai trò**.
- **Chống ghi trùng:** kiểm tra trạng thái trong transaction SQL Server `Serializable`; rowversion trên chứng từ.
- **Phân quyền:** ASP.NET Core Identity, vai trò Administrator / Manager / Warehouse / Production / Purchasing / Sales.
- **Audit log:** ghi nhận CREATE, UPDATE, SUBMIT, APPROVE, POST, CANCEL, COMPLETE, IMPORT, LOGIN; lọc theo hành động, đối tượng, người dùng, khoảng ngày và xuất CSV.
- **PWA:** manifest (`VPH ERP`), service worker, icon 192/512, trang offline. Chỉ cache tài nguyên tĩnh; **không cache trang nghiệp vụ đã đăng nhập**.
- **Responsive:** sidebar drawer trên mobile, bảng có vùng cuộn ngang, form và KPI co giãn theo màn hình.

## Kiến trúc

```
CV_ERP/
├─ src/
│  ├─ CvErp.Domain/          # Entity, enum, quy tắc miền
│  ├─ CvErp.Infrastructure/  # EF Core, Identity stores, seeding, services, reporting
│  └─ CvErp.Web/             # MVC controllers, Razor views, view models, hosting, wwwroot, PWA
├─ analytics/                # Pipeline dự báo SARIMA (Python) + test
├─ docs/screenshots/         # Ảnh giao diện dùng trong README
├─ tests/CvErp.Web.Tests/    # Integration tests (xUnit + WebApplicationFactory)
├─ tools/Generate-PwaIcons.ps1
└─ CV_ERP.slnx
```

### Quyết định thiết kế quan trọng

- **`InventoryTransactions` là single source of truth** cho tồn kho. Không có cột “tồn kho” cập nhật trực tiếp trên vật tư; mọi số dư đều được tổng hợp từ sổ cái.
- **BOM snapshot:** mỗi lệnh sản xuất có bảng `ProductionOrderMaterials` riêng, chụp số lượng và đơn giá tại thời điểm tạo lệnh.
- **Số thập phân:** tất cả số lượng/đơn giá/giá trị dùng `decimal(18,4)` để tránh sai số dấu phẩy động.
- **Văn hóa dữ liệu:** input số/ngày dùng `InvariantCulture` (dấu chấm thập phân), hiển thị tiếng Việt định dạng thủ công qua `UiText`; tránh lỗi `37,08` bị hiểu thành `3708` trên máy có locale vi-VN.
- **Transaction:** ghi sổ kho, cấp phát vật tư và hoàn thành sản xuất chạy trong transaction SQL Server với isolation `Serializable`.
- **Cảnh báo tồn kho theo tổng:** job nền, dashboard và `vw_InventoryOnHand` cùng dùng quy tắc tổng tồn toàn hệ thống; tránh một vật tư nằm nhiều kho bị đánh giá sai.
- **Thông báo bền vững:** cảnh báo lưu trong database với khóa chống trùng theo vật tư; trạng thái đọc theo từng user nên tắt trình duyệt hay đổi máy vẫn đọc lại được.
- **Excel all-or-nothing:** đọc và validate toàn bộ file trước; chỉ mở transaction ghi khi không còn lỗi, nên file lỗi không để lại dữ liệu nửa vời.
- **Giá vốn bình quân di động:** suy ra từ sổ cái theo từng kho; xuất kho/điều chuyển/cấp phát chốt lại đơn giá thực tế khi ghi sổ, tránh lệch giá do đơn giá chuẩn cũ.
- **Lô là chiều truy xuất, không phải chiều giá:** tồn và giá vốn vẫn tổng hợp từ sổ cái; lô quyết định xuất lô nào (FEFO) và hạn dùng, không thay đổi công thức bình quân theo kho.
- **Giá thành chốt tại thời điểm hoàn thành:** `ProductionOutput.TotalCost` và giá trị nhập kho thành phẩm bằng NVL thực tế + nhân công + khấu hao + chi phí chung; chi phí sau hoàn thành bị khóa để không làm lệch giá trị tồn đã ghi sổ.
- **Mẫu in là dữ liệu, không hard-code:** 7 section lưu JSON trong `DocumentTemplates`; thêm biến thể in chỉ cần clone và sửa cấu hình, không phát hành lại ứng dụng.
- **Hóa đơn là chứng từ pháp lý bất biến:** bên bán/bên mua và dòng hàng được snapshot tại thời điểm phát hành; sửa danh mục hay hồ sơ công ty sau đó không làm thay đổi bản in cũ. Hủy hóa đơn giữ số, hóa đơn thay thế tham chiếu bản bị hủy và cấp số mới.
- **Hồ sơ công ty/chức danh có chiều thời gian:** bản in chứng từ cũ dùng đúng pháp nhân và chức danh tại ngày lập; lịch sử chỉ nối tiếp, không sửa lùi.
- **Tệp scan ngoài webroot:** nội dung do người dùng tải lên không nằm trong thư mục tĩnh; mọi lần tải xuống đều qua controller có xác thực và kiểm tra quyền.
- **PWA an toàn:** service worker chỉ precache `offline.html`, icon và manifest; tài nguyên tĩnh dùng cache-first; navigation luôn ưu tiên mạng và trả trang offline khi mất kết nối.

## Luồng nghiệp vụ

### Chứng từ kho

```
Nháp ──Trình duyệt──▶ Chờ duyệt ──Phê duyệt──▶ Đã duyệt ──Ghi sổ──▶ Đã ghi sổ
  │                        │                       │
  └────────────── Hủy ─────┴───────────────────────┘
```

- Chỉ chứng từ **Đã duyệt** mới được ghi sổ.
- Ghi sổ tạo giao dịch sổ cái; phiếu nhập tạo bút toán dương, phiếu xuất tạo bút toán âm, điều chuyển tạo cặp bút toán âm/ dương ở hai kho.
- Chứng từ đã ghi sổ không thể sửa hoặc hủy.

### Lệnh sản xuất

```
Nháp ──▶ Chờ duyệt ──▶ Đã duyệt ──(cấp phát vật tư)──▶ Đang sản xuất ──▶ Hoàn thành
```

- Chỉ lệnh **Đã duyệt** hoặc **Đang sản xuất** mới được cấp phát vật tư / hoàn thành.
- Ghi sổ phiếu cấp phát đầu tiên tự động chuyển lệnh sang **Đang sản xuất**.
- Hoàn thành lệnh tạo `ProductionOutput` và giao dịch nhập kho thành phẩm; không cho hoàn thành lần hai.

### Công thức chênh lệch

```
Chênh lệch chi phí = Chi phí vật tư thực tế (phiếu cấp phát đã ghi sổ)
                    − Chi phí định mức (BOM × số lượng kế hoạch)
Tỷ lệ chênh lệch   = Chênh lệch / Chi phí định mức × 100%
```

Chênh lệch dương: thực tế cao hơn định mức (hao hụt, cấp vượt, giá tăng).
Chênh lệch âm: thực tế thấp hơn định mức.

## Phân quyền

| Nghiệp vụ | Administrator | Manager | Warehouse | Production | Purchasing | Sales |
|---|:---:|:---:|:---:|:---:|:---:|:---:|
| Xem dashboard kho / sản xuất | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| Xem chênh lệch chi phí, audit log | ✓ | ✓ |  |  |  |  |
| Quản lý người dùng | ✓ |  |  |  |  |  |
| Tạo/sửa danh mục, BOM | ✓ | ✓ |  |  |  |  |
| Lập/trình duyệt chứng từ kho | ✓ |  | ✓ |  | ✓ |  |
| Phê duyệt chứng từ kho | ✓ | ✓ |  |  |  |  |
| Ghi sổ chứng từ kho | ✓ |  | ✓ |  |  |  |
| Lập/trình duyệt lệnh sản xuất | ✓ |  |  | ✓ |  |  |
| Phê duyệt lệnh sản xuất | ✓ | ✓ |  |  |  |  |
| Lập/trình duyệt phiếu cấp phát | ✓ |  |  | ✓ |  |  |
| Phê duyệt phiếu cấp phát | ✓ | ✓ |  |  |  |  |
| Ghi sổ phiếu cấp phát | ✓ |  | ✓ |  |  |  |
| Ghi nhận hoàn thành lệnh | ✓ |  |  | ✓ |  |  |
| Quản trị hồ sơ công ty, phòng ban, mẫu chứng từ | ✓ |  |  |  |  |  |
| In chứng từ A4, tải bản scan ký | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| Xóa tệp đính kèm | ✓ |  |  |  |  |  |
| Tra cứu lưu trữ đối chiếu | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| Quản lý khách hàng, lập/sửa đơn bán | ✓ | ✓ |  |  |  | ✓ |
| Xác nhận đơn bán (sinh phiếu xuất Nháp) | ✓ | ✓ |  |  |  | ✓ |
| Phát hành hóa đơn | ✓ | ✓ |  |  |  | ✓ |
| Hủy hóa đơn | ✓ | ✓ |  |  |  |  |

## Công nghệ

- **Backend:** ASP.NET Core 10 MVC, C#, EF Core 10 (SQL Server), ASP.NET Core Identity.
- **QR:** QRCoder 1.9 (sinh SVG phía server), `BarcodeDetector` API cho quét camera.
- **Excel:** ClosedXML 0.105 đọc/ghi `.xlsx`, sinh file mẫu có sheet hướng dẫn.
- **Giá vốn:** bình quân di động theo kho, suy ra từ sổ cái; không dùng thư viện ngoài.
- **Frontend:** Razor, Bootstrap 5.3.3, Bootstrap Icons 1.11.3, jQuery, Chart.js 4.4.7.
- **PWA:** Web App Manifest, service worker, offline fallback, icon 192/512; tên cài đặt **VPH ERP**.
- **Thư viện vendor** được lưu local trong `src/CvErp.Web/wwwroot/lib` để demo không phụ thuộc CDN.

## Chạy dự án

### Yêu cầu

- .NET SDK **10.0**.
- SQL Server Express (mặc định `.\SQLEXPRESS`) hoặc SQL Server khác.
- Windows được khuyến nghị cho script icon, nhưng ứng dụng chạy đa nền tảng.

### Cấu hình

Chuỗi kết nối mặc định trong `src/CvErp.Web/appsettings.json`:

```json
"Default": "Server=.\\SQLEXPRESS;Database=CvErp;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true"
```

Đổi `Server` / `Database` nếu môi trường khác. Ứng dụng dùng integrated security, không cần mật khẩu SQL.

### Chạy

```powershell
dotnet restore
dotnet build CV_ERP.slnx
dotnet run --project src/CvErp.Web
```

Mở `http://localhost:5088`.

`launchSettings.json` đặt sẵn `ASPNETCORE_ENVIRONMENT=Development` và URL trên. Khi chạy Development, ứng dụng tự động:

1. Chạy migration EF Core.
2. Seed dữ liệu demo nếu database chưa có vật tư.

Sau lần chạy đầu, chạy `database\run-views.ps1` (hoặc dùng `tools\run-demo.ps1`) để tạo 17 SQL view báo cáo — cần cho trang `/Reports/InventoryPolicy`, `/Reports/Quality`, dự báo và nguồn Power BI.

Nếu chạy không dùng launch profile:

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project src/CvErp.Web --urls http://localhost:5088
```

### Chạy demo một lệnh

```powershell
powershell -ExecutionPolicy Bypass -File tools\run-demo.ps1
```

Script tự khởi động ứng dụng, chờ web sẵn sàng, tạo 17 SQL view rồi in URL và tài khoản demo. Có thể truyền `-Server`, `-Database`, `-Url` nếu môi trường khác.

### Chạy dự báo sản lượng

```powershell
pip install -r analytics/requirements.txt
python analytics/forecast.py --server ".\SQLEXPRESS" --database CvErp
```

Script đọc 24 tháng từ `vw_OutputMonthly`, backtest 6 tháng, ghi `ForecastRuns`/`ForecastResults` và xuất CSV trong `artifacts/`. Mở `/Reports/Forecast` để xem kết quả; Power BI đọc qua `vw_ForecastMonthly`. Có thể dùng `--input-csv` + `--no-db` để chạy offline hoặc `--horizon`, `--holdout`, `--history` để đổi cấu hình. `tools\reset-db.ps1` tự chạy dự báo sau khi seed nếu đã cài Python packages; thiếu Python thì bỏ qua.

### Backup và reset dữ liệu demo

```powershell
# Sao lưu vào backups/ (đã gitignore)
powershell -ExecutionPolicy Bypass -File tools\backup-db.ps1

# Xóa database, tạo lại + seed + view (cần -Force để không hỏi lại)
powershell -ExecutionPolicy Bypass -File tools\reset-db.ps1 -Force
```

### Tạo lại database sạch (thủ công)

```powershell
sqlcmd -S .\SQLEXPRESS -E -C -Q "ALTER DATABASE CvErp SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE CvErp;"
dotnet run --project src/CvErp.Web
powershell -ExecutionPolicy Bypass -File database\run-views.ps1 -Server ".\SQLEXPRESS" -Database CvErp
```

Hoặc dùng EF CLI (nếu đã cài `dotnet-ef`):

```powershell
dotnet ef database drop --project src/CvErp.Infrastructure --startup-project src/CvErp.Web
```

Migration có sẵn: `InitialCreate`, `AddNotifications` (bảng thông báo in-app), `AddApprovalLimits` (hạn mức duyệt theo vai trò).

```powershell
dotnet ef database update --project src/CvErp.Infrastructure --startup-project src/CvErp.Web
```

### Tạo lại icon PWA

```powershell
powershell -ExecutionPolicy Bypass -File tools/Generate-PwaIcons.ps1
```

### Chạy bằng Docker Compose (4.3, tùy chọn)

Không cần cài .NET SDK, SQL Server hay sqlcmd trên máy — chỉ cần Docker (Linux container). Gồm 2 container: `db` (SQL Server 2022 **Express**, miễn phí) và `web` (ảnh build từ `Dockerfile`, chạy user không phải root). Container SQL cần khoảng **2 GB RAM**.

```powershell
Copy-Item .env.example .env      # rồi đặt MSSQL_SA_PASSWORD mạnh trong .env (file đã gitignore)
docker compose up --build -d
# Web: http://localhost:5090 · Swagger: http://localhost:5090/swagger · đăng nhập bằng tài khoản demo bên dưới
docker compose down               # dừng; thêm -v để xóa cả dữ liệu
```

- Khi khởi động, `web` tự chạy migration + seed (`Database__MigrateOnStartup`) và tự áp script 17 view báo cáo (`Database__ReportingViewsScript`, không cần sqlcmd).
- Dữ liệu SQL, khóa Data Protection (cookie/token API không mất khi khởi động lại) và tệp đính kèm nằm trên 3 volume `cverp-sql`, `cverp-keys`, `cverp-attachments`.
- `EINVOICE_PROVIDER=Mock` trong `.env` để bật hóa đơn điện tử giả lập. Mô hình dự báo Python (`analytics/forecast.py`) không đóng gói trong ảnh — chạy từ máy host trỏ vào SQL của container nếu cần.
- Chạy local như cũ (`toolsun-demo.ps1`, SQL Server Express Windows) không thay đổi.

## Tài khoản demo

| Vai trò | Tên đăng nhập | Mật khẩu | Phạm vi chính |
|---|---|---|---|
| Administrator | `admin` | `Admin@123` | Toàn quyền, quản lý người dùng |
| Manager | `manager` | `Manager@123` | Phê duyệt, danh mục, báo cáo chênh lệch, audit |
| Warehouse | `kho` | `Kho@123` | Chứng từ kho, ghi sổ, tồn kho |
| Production | `sanxuat` | `Sanxuat@123` | Lệnh sản xuất, cấp phát, hoàn thành |
| Purchasing | `muahang` | `Muahang@123` | Lập/trình duyệt phiếu nhập kho |
| Sales | `kinhdoanh` | `Kinhdoanh@123` | Khách hàng, đơn bán, phát hành hóa đơn |

> Mật khẩu chỉ dùng cho môi trường demo. Không triển khai nguyên trạng tài khoản này ra Internet.

## Dữ liệu mẫu

Seeder tạo dữ liệu tương đối so với ngày chạy, theo kịch bản nhà máy sợi:

- 20 vật tư / thành phẩm: 12 nguyên vật liệu (xơ cotton, xơ polyester, hóa chất, bao bì) và 8 thành phẩm sợi (CVCM, CVCD, TCCM, TCCD, RECY — Ne 30 và Ne 26); 3 kho, 5 nhà cung cấp.
- 5 định mức BOM cho 5 dòng sợi Ne 30.
- **3.0 — 24 tháng lịch sử theo mùa vụ + Tết thực tế:** 125 lệnh sản xuất (120 lệnh lịch sử đã hoàn thành + 5 lệnh tháng hiện tại đủ trạng thái Nháp → Hoàn thành); sản lượng cao điểm tháng 3–4 và 9–11; tháng chứa Tết giảm theo số ngày công bị mất (Tết 2025 rơi vào tháng 1, Tết 2026 vào tháng 2), tháng sau hồi phục 0,97.
- 231 chứng từ kho: 56 phiếu nhập NVL/bao bì theo tháng-quý, 170 phiếu xuất bán đã ghi sổ, 1 phiếu nhập chờ duyệt, 1 phiếu xuất đã duyệt, 1 phiếu xuất đã ghi sổ, 1 phiếu điều chuyển đã ghi sổ và 1 phiếu nhập lô dầu quá hạn demo.
- 123 phiếu cấp phát vật tư (121 đã ghi sổ, 1 chờ duyệt, 1 đang sản xuất), 121 phiếu ghi nhận sản lượng.
- 320 lô vật tư/thành phẩm; các lô được cấp phát/xuất bán theo FEFO, còn 1 lô dầu bôi trơn đã quá hạn 200 kg để demo cảnh báo. **8 mặt hàng sợi thành phẩm cũng quản lý lô**: tồn đầu kỳ chia 2 lô mỗi mặt hàng và mỗi lệnh hoàn thành sinh 1 lô mang số lệnh.
- 366 khoản chi phí vận hành (nhân công/khấu hao/chi phí chung) cho 122 lệnh đã hoặc đang sản xuất; 3 định mức chi phí (4.500 / 2.000 / 1.800 đ/kg).
- 4 khách hàng, 170 đơn bán và 170 hóa đơn trải 24 tháng; lịch sử bán hàng đi kèm phiếu xuất FEFO đã ghi sổ.
- Khoảng 1.560 giao dịch sổ cái kho, tổng sản lượng tốt 24 tháng khoảng 12.770 tấn; doanh thu hóa đơn hiệu lực khoảng 1,20 nghìn tỷ đ.
- 1 vật tư dưới định mức theo tổng tồn (dầu bôi trơn cọc sợi) — cố ý để sẵn nhằm demo cảnh báo tự động; cảnh báo được tạo sau khi ứng dụng khởi động.
- **3.2 - tham số chính sách tồn kho:** mỗi vật tư có lead time, chi phí đặt hàng và tỷ lệ lưu kho; kết quả demo phân loại **6 A / 3 B / 11 C**, có **2 mã dưới ROP** (COT-BR và OIL-SP) với tổng giá trị đề xuất ~1,24 tỷ đ. COT-BR nằm trên `MinStock` nhưng dưới ROP do nhu cầu và lead time 30 ngày; OIL-SP lấy ROP bằng `MinStock` 12.000 kg.
- Audit log mẫu cho các thao tác chính.

> Số liệu trên là của lần seed gần nhất; seeder dùng ngày chạy làm mốc nên một vài con số (giao dịch, cảnh báo tồn) có thể lệch nhẹ giữa các lần tạo database.

## API nội bộ phục vụ giao diện

Các endpoint JSON dưới đây phục vụ JavaScript của trang web và yêu cầu phiên đăng nhập (cookie). API cho tích hợp/di động là **REST API v1** (`/api/v1`, bearer token, Swagger) — xem mục 4.1 ở phần tính năng:

| Endpoint | Mục đích |
|---|---|
| `GET /Stock/ItemInfo?itemId=1` | Mã, tên, ĐVT, đơn giá chuẩn của vật tư |
| `GET /Stock/Availability?warehouseId=1&itemId=1` | Tồn khả dụng theo kho |
| `GET /Stock/Lots?warehouseId=1&itemId=1` | Danh sách lô còn tồn, sắp xếp FEFO, kèm cờ quá hạn/sắp hết hạn |
| `GET /Stock/ResolveBarcode?code=CVERP:ITEM:OIL-SP` | Tra QR/mã vật tư, tồn tổng và tồn theo từng kho |
| `GET /ProductionOrders/BomPreview?productId=18&quantity=10` | Nhu cầu vật tư theo BOM cho số lượng kế hoạch |
| `GET /Notifications/Latest` | Số thông báo chưa đọc và 6 thông báo mới nhất cho chuông |

## Kiểm thử tự động

272 test C# chạy trên ứng dụng thật + database riêng `CvErp_Test` (không đụng dữ liệu demo `CvErp`):
```powershell
dotnet test tests\CvErp.Web.Tests\CvErp.Web.Tests.csproj
```

Phạm vi: ghi sổ phiếu nhập/xuất/điều chuyển, chặn xuất vượt tồn, ghi sổ lần hai, workflow trình duyệt → phê duyệt → ghi sổ, hủy chứng từ + audit log, cấp phát vật tư → hoàn thành lệnh, chặn hoàn thành lần hai, BOM snapshot, sinh số chứng từ (kể cả nhiều phiên cùng cấp số đầu tiên của năm), **kỳ ghi sổ: chặn ngày tương lai và kỳ đã khóa khi trình/ghi sổ, xuất lùi ngày không làm âm tồn quá khứ theo vật tư và theo lô**, đăng nhập/phân quyền, định dạng CSV; cảnh báo tồn kho, trạng thái đọc theo người dùng, chuông/trang thông báo; QR payload, tra mã, in nhãn, ô quét trong form; nhập Excel danh mục, cập nhật mã đã có, chặn lỗi dòng và tạo phiếu nhập Nháp; giá vốn bình quân di động khi xuất kho/điều chuyển/cấp phát và endpoint giá vốn cho UI; maker ≠ checker so cả người trình và người tạo (phiếu kho, cấp phát, lệnh SX), hạn mức duyệt theo vai trò, **hạn mức tính trên giá trị server định giá theo bình quân (đơn giá người lập nhập không lách được), ghi sổ chặn khi giá trị định giá lại vượt hạn mức người đã duyệt**, duyệt trùng, duyệt chứng từ đã hủy; **quản lý lô: nhập lô, FEFO, chặn vượt tồn lô, lô quá hạn vẫn cho xuất + cảnh báo audit, điều chuyển giữ lô, cấp phát theo lô, nhập Excel cột lô/hạn dùng, thành phẩm quản lý lô — mỗi lệnh hoàn thành sinh một lô mang số lệnh**; **giá thành đầy đủ: cộng nhân công + khấu hao + chi phí chung khi hoàn thành, khóa chi phí sau hoàn thành, định mức chi phí, audit COST/COST_DELETE**; **chứng từ in ký: hồ sơ công ty theo phiên bản, chức danh theo ngày, mẫu in 7 section + clone, in A4 5 chữ ký, upload scan ≤ 10 MB và cảnh báo thiếu scan, lưu trữ lọc theo năm/trạng thái/scan + CSV**; **bán hàng & hóa đơn: đơn bán sinh phiếu xuất Nháp phân bổ FEFO, chặn xuất hóa đơn khi phiếu chưa ghi sổ hoặc số lượng đã xuất lệch đơn bán, phiếu xuất bán chỉ được đổi lô/tách dòng (giữ kho và tổng số lượng), cấp số 7 chữ số liên tục theo series, ngày hóa đơn không ở tương lai và không lùi trước hóa đơn mới nhất cùng series, hủy giữ số + hóa đơn thay thế, snapshot bên mua/bên bán, in A4 đúng mẫu, archive và view doanh thu**; **dữ liệu lịch sử 24 tháng: phủ đủ tháng, mùa vụ biên độ ≥ 25%, tồn không âm, hóa đơn liên tục theo series, backfill idempotent, báo cáo + CSV, backfill bổ sung bán hàng cho database thiếu doanh số**; **dự báo SARIMA: đọc lần chạy mới nhất, render trang + CSV, tổng hợp khoảng tin cậy theo tháng**; **ABC-XYZ: ROP/EOQ trên dữ liệu xác định, phân lớp X/Y/Z theo CV, biên CV, safety stock σ>0, loại điều chuyển, edge case, view thiếu, coverage, ROP alert, parity bảng Tết, trang + CSV**; **SPC theo lô: giới hạn Laney p′ khớp tính tham chiếu, chưa đủ lô/lô rỗng/lô ngoài cửa sổ, sản phẩm không lỗi, seed chỉ báo 2 lô bất thường, cảnh báo lô mới vượt UCL đúng một lần, trang + CSV**; **OEE: gộp theo tổng, view khớp tham chiếu, Pareto, validate nhật ký ca, form + phân quyền**; **trợ lý hỏi dữ liệu: 30 ca SQL injection/bypass, phân quyền view theo vai trò, bộ câu mẫu, giới hạn dòng/ô/đồng thời, trang /Chat**.

Ngoài bộ test C#, pipeline Python có 10 test độc lập (`python analytics/test_forecast.py`) chạy trên dữ liệu tổng hợp: WAPE/MASE/độ phủ khoảng tin cậy trên số liệu biết trước, cửa sổ rolling-origin, SARIMA thắng baseline seasonal-naive, kiểm tra 30 dòng dự báo, thứ tự tháng, cận tin cậy, tháng thiếu ở giữa được điền, thiếu tháng cuối thì bỏ qua sản phẩm (tránh lệch nhãn tháng), hệ số Tết theo ngày thực tế và dự báo tháng Tết thấp hơn tháng kế tiếp.

Mặc định test dùng `.\SQLEXPRESS`; đổi server bằng biến môi trường `CV_ERP_TEST_SERVER`. CI chạy cùng bộ test trên LocalDB, kiểm tra 17 view, độ phủ lịch sử ≥ 24 tháng, **cài Python và chạy SARIMA thật trên `CvErp_Test`** (30 dòng, 5 sản phẩm, 6 tháng, MAPE hợp lệ, 5 dòng đánh giá, WAPE ≤ seasonal-naive, rolling-origin ≥ 3 cửa sổ), kiểm tra ABC-XYZ (≥ 20 mã, ROP ≥ safety stock), SPC (5 sản phẩm có giới hạn Laney, 0 ≤ LCL ≤ CL ≤ UCL, có lô vượt UCL), OEE (3 máy seed, 0 dòng mâu thuẫn, OEE tổng 60–95%), đơn mua (không nhận vượt, % nhận trong 0–100, hàng đang đặt của ABC-XYZ khớp dòng PO mở), kiểm kê (mỗi dòng lệch có đúng một bút toán điều chỉnh cùng lô, giá trị view khớp sổ cái), đối chiếu quy tắc `IsBelowMinStock` và cấu trúc PBIP.

## Kiểm thử thủ công đã thực hiện

- Đăng nhập cả 6 vai trò; kiểm tra menu và quyền truy cập từng route.
- Tạo phiếu nhập kho → trình duyệt → phê duyệt → ghi sổ; xác nhận tồn kho tăng.
- Ghi sổ lần hai: bị chặn, không phát sinh giao dịch trùng.
- Tạo phiếu xuất vượt tồn → phê duyệt → ghi sổ: bị chặn, không phát sinh giao dịch.
- Hủy chứng từ trước ghi sổ: trạng thái chuyển `Cancelled`, lưu lý do và audit log.
- Lệnh sản xuất: tạo → trình duyệt → phê duyệt → cấp phát vật tư → ghi sổ → hoàn thành; xác nhận thành phẩm nhập kho và chi phí thực tế.
- Hoàn thành lệnh lần hai: bị chặn.
- Kiểm tra line editor: thêm/xóa dòng, reindex, tự điền đơn giá, tính thành tiền, cảnh báo tồn khả dụng.
- Kiểm tra BOM preview: đổi thành phẩm/số lượng, bảng nhu cầu cập nhật.
- Kiểm tra Chart.js trên 3 dashboard và 3 báo cáo.
- Kiểm tra ABC-XYZ: 20 mã đủ 3 nhóm A/B/C, Pareto riêng NVL/thành phẩm (lũy kế đạt 100% trong từng loại), ma trận 3×3, 2 mã dưới ROP (COT-BR, OIL-SP), ROP/EOQ khớp công thức và xuất CSV.
- Kiểm tra audit log: lọc theo hành động/đối tượng/người dùng/ngày, xuất CSV.
- Kiểm tra OEE (sau `reset-db`): `/Reports/Oee` 12 tháng OEE 81,1% (A 91,7%, P 90,9%, Q 97,3%), SC-03 thấp nhất 80,5%, ca 3 thấp nhất 79,4%, Pareto dừng máy vệ sinh 40% → đổi mặt hàng 23% → hỏng máy 17%; form `/MachineLogs/Create` tính thử khớp công thức (375 phút chạy, OEE 76,6%); không lỗi console.
- Kiểm tra trợ lý hỏi dữ liệu: Quản lý hỏi "Vật tư nào cần đặt hàng vì dưới điểm đặt hàng (ROP)?" → 2 dòng (COT-BR, OIL-SP) từ `vw_InventoryAbcXyz`, đủ 10 câu mẫu và 15 nguồn; Sản xuất thấy 7 câu mẫu và 9 nguồn, hỏi chênh lệch chi phí bị chặn "Vai trò của bạn không được xem dữ liệu vw_MaterialCostVariance"; login chỉ đọc `cverp_chat_reader` thử trên SQL Express: đọc view được, đọc `AspNetUsers` và `DELETE Items` bị từ chối (Msg 229).
- Kiểm tra SPC chất lượng: p-chart 5 sản phẩm, σz 16,6–27,3, RECY-30 (9 tháng trước) và CVCM-30 (tháng hiện tại) là 2 điểm đỏ vượt UCL, bảng lô ngoài giới hạn và CSV khớp view `vw_QualityLotSpc`; chuông có cảnh báo lô CVCM-30.
- Cảnh báo tồn kho: chờ job nền tạo thông báo OIL-SP, chuông hiển thị badge 1; mở thông báo chuyển tới danh sách tồn thấp; trạng thái đọc lưu theo tài khoản.
- Quét lại thủ công trên trang Thông báo; đánh dấu tất cả đã đọc và kiểm tra badge biến mất.
- In nhãn QR cho OIL-SP với 2 nhãn/mã; kiểm tra QR, mã, tên, ĐVT và bố cục A4 khi print preview.
- Quét payload `CVERP:ITEM:OIL-SP` và mã gõ tay vào ô quét của phiếu nhập kho: dòng được chọn, đơn giá tự điền, số lượng được focus.
- Quét mã không tồn tại: hiển thị lỗi, không thêm dòng; thử camera và ô nhập mã dự phòng trong modal.
- Tải file mẫu Excel, thử upload file có mã trùng/dòng thiếu dữ liệu → báo lỗi theo dòng, không ghi database.
- Import 2 vật tư hợp lệ → danh sách có đủ; import lại với *Cập nhật vật tư đã tồn tại* → cập nhật đúng trường.
- Import phiếu nhập 2 dòng → tạo phiếu Nháp, đúng kho/NCC/tổng tiền; kiểm tra role kho chỉ thấy luồng phiếu nhập.
- Giá vốn bình quân: nhập 10 kg @ 10.000 và 10 kg @ 20.000; xuất 5 kg → ghi sổ dùng 15.000 đ/kg, thẻ kho và tổng tiền đúng; điều chuyển giữ nguyên giá vốn nguồn.
- Phân quyền duyệt: admin lập phiếu → trình duyệt → tự duyệt bị chặn với cảnh báo trên UI và thông báo server; manager duyệt hộ thành công; phiếu vượt hạn mức của manager bị chặn; sửa hạn mức tại `/Users/ApprovalLimits` và kiểm tra audit log.
- Quản lý lô: lập phiếu xuất COT-VN → danh sách lô tự chọn FEFO; đổi sang OIL-SP → lô quá hạn được chọn kèm cảnh báo đỏ; lưu → trình duyệt → manager duyệt → kho ghi sổ thành công; tồn lô giảm 200 → 190 kg và audit log ghi "lô quá hạn".
- Nhập kho: chọn vật tư quản lý lô → ô Số lô bắt buộc, Hạn dùng tùy chọn; lưu nháp thành công.
- Nhập Excel phiếu nhập: file mẫu có cột Số lô/Hạn dùng; dòng thiếu lô của vật tư quản lý lô bị báo lỗi theo số dòng.
- Kiểm tra `vw_LotExpiry`: 91 dòng tồn lô (19 NVL + 72 thành phẩm; số dòng dao động nhẹ theo yếu tố ngẫu nhiên của seed), không còn dòng nào của vật tư không quản lý lô, cờ quá hạn/sắp hết hạn đúng với lô dầu demo.
- Giá thành đầy đủ: mở lệnh hoàn thành → thấy cơ cấu NVL + nhân công + khấu hao + chi phí chung và giá thành/đơn vị; mở lệnh đang sản xuất → ghi nhận thêm 1.000.000 đ nhân công, tổng giá thành tăng đúng; lệnh hoàn thành không còn nút ghi nhận/xóa chi phí.
- Trang `/ProductionOrders/CostRates`: sửa 3 định mức chi phí, lưu thành công và audit log ghi `COST_RATE`.
- `vw_ProductionCost`: 60 dòng lệnh, tổng giá thành = NVL + 3 cấu phần vận hành.
- Hồ sơ công ty: tạo phiên bản mới hiệu lực hôm nay → bản cũ tự đóng; mở bản in chứng từ 2024 → hiển thị đúng pháp nhân cũ.
- Phòng ban/chức danh: gán chức danh mới cho tài khoản kho → in lại phiếu cũ vẫn giữ chức danh tại ngày lập; thử lùi ngày phân công → bị chặn.
- Mẫu chứng từ: sửa JSON section, clone `STOCK_OUT_TRANSPORT`, đặt mặc định → mở in thấy đúng mẫu/số liên.
- In A4 phiếu xuất kho kiêm vận chuyển nội bộ PX-2026-0002: 5 khối chữ ký, ô đóng dấu, logo, MST, bảng lô/hạn dùng, tổng tiền và chân trang tra cứu.
- Đính kèm scan PDF cho PX-2026-0002 → chuyển “Đã có bản scan ký”; tải lại file thành công; thử file `.exe`/quá 10 MB → bị chặn.
- Lưu trữ: lọc năm 2030 + “Đã có scan” → đúng 1 dòng; bỏ lọc scan → 0 dòng; xuất CSV mở được bằng Excel, có cột bản scan ký.
- Bán hàng: tạo đơn nháp → xác nhận → sinh phiếu xuất Nháp phân bổ lô FEFO; thủ kho ghi sổ phiếu xuất; phát hành hóa đơn → số 7 chữ số cấp tự động, đơn chuyển “Đã xuất hóa đơn”.
- Hóa đơn: hủy hóa đơn đang hiệu lực → số cũ được giữ; phát hành lại → số mới tăng liên tục và tham chiếu hóa đơn bị hủy. Sửa tên khách hàng sau đó → bản in cũ vẫn giữ tên tại thời điểm phát hành.
- In hóa đơn A4: mẫu 01GTKT0/001, ký hiệu AA/26E, 3 liên, số 7 chữ số, thuế GTGT, tổng thanh toán và tiền bằng chữ.
- Lưu trữ: lọc “Hóa đơn” → thấy cả hóa đơn hủy và hóa đơn thay thế, mở được bản in A4; `vw_SalesRevenue` chỉ tổng hợp hóa đơn đang hiệu lực.
- Phân quyền: `kinhdoanh` lập được đơn/hóa đơn; `kho` mở `/SalesOrders/Create` bị chuyển AccessDenied; hủy hóa đơn chỉ admin/manager.
- Kiểm tra PWA: manifest, service worker active, icon; dừng server và điều hướng trang nghiệp vụ → hiển thị trang offline, không lộ nội dung cũ.
- Kiểm tra responsive ở 390×844: topbar, KPI, bảng cuộn ngang, sidebar drawer.

## Cấu trúc thư mục chính

```
src/CvErp.Domain/
  Entities/            # Item, Warehouse, Supplier, Bom, StockDocument, CompanyProfile,
                       # Department, UserDepartment, DocumentTemplate, DocumentAttachment, ...
  Documents/           # DocumentPrintModel và cấu hình 7 section mẫu in
  Enums/               # DocumentStatus, ProductionOrderStatus, DocumentTemplateKind, ...
  Constants/           # AppRoles

src/CvErp.Infrastructure/
  Data/                # AppDbContext, AppDbContextFactory, DbSeeder (+ DbSeeder.Documents)
  Migrations/          # InitialCreate, AddNotifications, AddApprovalLimits, AddLotTracking,
                       # AddProductionCosts, AddDocumentPrintingAndArchive
  Services/            # InventoryService, ProductionService, WorkflowService,
                       # NumberSequenceService, AuditService, ReportingService,
                       # NotificationService, LotService, InventoryQueryService,
                       # ExcelImportService (facade), ItemExcelImportService,
                       # ReceiptExcelImportService, InventoryCostingService,
                       # CompanyProfileService, DepartmentService, DocumentTemplateService,
                       # DocumentPrintService, AttachmentService, ArchiveService
  Reporting/           # Report models
  Chat/                # Trợ lý hỏi dữ liệu 3.5: ChatCatalog, SqlSafetyValidator (ScriptDom),
                       # ChatQueryExecutor, IChatSqlGenerator + câu hỏi mẫu, ChatService
  Common/              # BusinessRuleException, UserContext

src/CvErp.Web/
  Controllers/         # Account, Dashboard, Items, StockDocuments, Stock,
                       # ProductionOrders, MaterialIssues, Reports, AuditLogs,
                       # Notifications, Imports, Users, CompanyProfiles, Departments,
                       # DocumentTemplates, Print, Attachments, Archive
  Hosting/             # LowStockAlertHostedService (IHostedService)
  ViewComponents/      # NotificationBellViewComponent
  ViewModels/
  Views/
  Helpers/             # UiText, ErpLookups, Csv, ItemQr
  Filters/             # BusinessRuleExceptionFilter
  wwwroot/
    css/site.css
    css/print.css      # Khổ A4, toolbar ẩn khi in
    js/site.js         # line editor, BOM preview, charts, shell, PWA
    manifest.webmanifest
    sw.js
    offline.html
    icons/
    lib/
```

## Hạn chế và hướng phát triển

- Quản lý **lô và hạn sử dụng** (FEFO); chưa quản lý serial. Lô quá hạn chỉ cảnh báo và vẫn cho xuất; giá vốn vẫn là **bình quân di động theo kho**, chưa hỗ trợ FIFO theo lô.
- Giá thành đầy đủ dùng **định mức chi phí bình quân trên đơn vị sản lượng** (không phải activity-based costing); chi phí thực tế do người dùng nhập, không tự động chấm công/khấu hao theo tài sản.
- Chưa có đa tiền tệ, đa ngôn ngữ và phân quyền theo phòng ban/chi nhánh.
- Hạn mức duyệt hiện cấu hình **theo vai trò** (chưa theo từng người dùng, chi nhánh hoặc loại chứng từ). Quy ước `MaxAmount = 0` là **không giới hạn** (dành cho Administrator; giao diện chặn số âm), và khi bảng hạn mức chưa có dòng nào thì không chặn (seeder luôn tạo 5 dòng). Đặt nhầm 0 cho vai trò khác sẽ mở hạn mức, nên chỉ Administrator được sửa.
- Quét camera QR phụ thuộc `BarcodeDetector` (Chrome/Edge/Android); trình duyệt khác dùng súng quét USB hoặc nhập mã tay.
- **REST API v1 (4.1):** chỉ đọc danh mục/tồn/chứng từ và các thao tác trình/duyệt/ghi sổ/hủy; chưa tạo/sửa chứng từ, bán hàng/hóa đơn qua API; token mã hóa bằng Data Protection nên khóa nằm trong hồ sơ người dùng Windows (chạy nhiều máy/container cần thư mục khóa dùng chung); chưa có API key cho hệ thống-với-hệ thống.
- Nhập Excel chỉ hỗ trợ `.xlsx`; chưa hỗ trợ `.xls`, CSV hoặc file nhiều sheet dữ liệu.
- **Chứng từ in ký:** mẫu in cấu hình JSON và in A4 bằng trình duyệt; **chưa có chữ ký số/PKI**, chưa OCR bản scan và chưa đồng bộ sang kho lưu trữ pháp lý bên ngoài. Tệp đính kèm lưu trên đĩa cục bộ (`App_Data/attachments`), phù hợp demo một máy; triển khai thật nên chuyển sang object storage.
- **Bán hàng & hóa đơn:** đã có khung dữ liệu, bản thể hiện in giấy **mô phỏng** và hủy/thay thế hóa đơn. Mẫu số/ký hiệu mặc định `01GTKT0/001`, series `AA` và số 7 chữ số theo quy cách cũ TT 39/2014; NĐ 123 + TT 78 dùng ký hiệu dạng `C26TAA` và bắt buộc hóa đơn điện tử. Chưa có luồng trả hàng bán. Ngày hóa đơn không được ở tương lai, không trước ngày đơn bán và không lùi trước hóa đơn mới nhất cùng ký hiệu (số tăng thì ngày cũng tăng); ký hiệu lấy theo năm của ngày hóa đơn (mẫu `AA/26E` → hóa đơn năm 2027 dùng `AA/27E`, D046) vì số hóa đơn bắt đầu lại mỗi năm. Database cũ được backfill lịch sử (trước 3.0) có thể có hóa đơn đánh số không theo thứ tự ngày; chạy `tools\reset-db.ps1` để có dữ liệu chuẩn. Seed mới chỉ có đơn đã xuất hóa đơn (lịch sử 24 tháng); đơn nháp/chờ hóa đơn và cặp hóa đơn hủy–thay thế được tạo theo kịch bản kiểm thử tay; từ 4.2 có **khung hóa đơn điện tử với nhà cung cấp giả lập** (`EInvoice:Provider = Mock`), **chưa kết nối nhà cung cấp thật** và chưa có chữ ký số/PKI hay XML đúng chuẩn cơ quan thuế; hạn ký 01 ngày làm việc chưa tính ngày lễ; hóa đơn điều chỉnh chỉ về giá trị, chưa gắn trả hàng/nhập lại kho. Loại hóa đơn (GTGT/bán hàng) chọn theo từng đơn thay vì theo phương pháp tính thuế doanh nghiệp đã đăng ký; hóa đơn bán hàng không tính thuế nên tổng tiền khác `GrandTotal` (đã gồm thuế) của đơn; mỗi đơn chỉ một thuế suất, chưa có KCT/KKKNT. Xác nhận đơn chưa giữ hàng: FEFO có thể phân bổ cùng một lô cho hai đơn, đến lúc ghi sổ phiếu xuất mới bị chặn thiếu tồn.
- **Sản xuất:** ngày hoàn thành lệnh (ngày nhập thành phẩm) luôn là ngày bấm hoàn thành, kể cả khi phiếu cấp phát ghi ngày trước đó. Lệnh hoàn thành với sản lượng tốt = 0 giữ chi phí trên lệnh nhưng chưa ghi nhận tổn thất sản xuất vào sổ.
- **Dự báo:** SARIMA chạy batch qua Python, đã hiệu chỉnh Tết theo ngày thực tế nhưng chưa dùng biến ngoại sinh khác (đơn hàng, giá xơ, lịch nghỉ ngoài Tết); chưa có scheduler tự động (sang tháng mới, trang dự báo cảnh báo lần chạy đã cũ và neo lịch sử theo lần chạy); dự báo của mô hình dự phòng seasonal naive dùng dải ±20% cố định chứ không phải khoảng tin cậy thống kê; PBIP hiện vẫn dùng 6 view, chưa bổ sung trang dự báo. **Dữ liệu seeder là synthetic** nên MAPE ~2,8% chứng minh pipeline chạy đúng chứ không chứng minh mô hình giỏi trên dữ liệu thật; sau differencing chỉ còn ~11 quan sát hiệu dụng; holdout và cả 4 cửa sổ rolling-origin đều rơi vào tháng 6–11 nên **không kiểm định được tháng Tết** (cần thêm năm dữ liệu). MAPE vẫn là trung bình cộng không trọng số (giữ để so với các lần chạy cũ), đã bổ sung WAPE gộp theo sản lượng. Độ phủ khoảng 80% thực tế 73% trên 30 điểm — dải hơi hẹp nhưng mẫu nhỏ nên chưa đủ để hiệu chỉnh.
- **ABC-XYZ:** lead time và chi phí đặt hàng/lưu kho là tham số người dùng nhập, chưa nối lịch sử giao hàng thực tế của nhà cung cấp; ROP giả định nhu cầu phân bố chuẩn, lead time hằng định; từ 3.6 vị thế tồn đã cộng hàng đang đặt của đơn mua đã duyệt; EOQ chỉ là gợi ý, chưa ràng buộc MOQ/đơn vị đóng gói. XYZ vẫn dùng CV thô nên sản phẩm có mùa vụ đặn có thể bị xếp Y/Z; hướng cải tiến là phân lớp theo forecast error. Cảnh báo dưới ROP chỉ tạo/đóng, chưa cập nhật số tồn hay nâng mức độ khi tồn về 0; mã vừa dưới `MinStock` vừa dưới ROP nhận hai cảnh báo.
- **SPC chất lượng:** p-chart chỉ theo lô (lệnh sản xuất) với cỡ mẫu tính bằng kg, chưa có ca/máy/lý do lỗi/phiếu QC nên chưa tách được nguồn biến động. Giới hạn Phase I tính lại trên mọi lô trong cửa sổ, **kể cả lô bất thường** (chưa loại điểm có nguyên nhân rồi tính lại, chưa khóa giới hạn chuẩn cho Phase II); chỉ áp dụng luật vượt 3σ, chưa có luật Western Electric/Nelson (chuỗi 8 điểm, xu hướng). σ<sub>z</sub> ước lượng từ moving range theo thứ tự ngày hoàn thành nên phụ thuộc thứ tự lô. Lỗi trong seed là nhiễu đều synthetic cộng 2 lô bất thường chủ động.
- **OEE:** nhật ký ca nhập tay (chưa nối PLC/IoT hay bộ đếm sản lượng tự động); một máy chỉ có một công suất định mức cho mọi chi số sợi (thực tế Ne 26 và Ne 30 khác tốc độ); thời gian không có đơn hàng chưa tách thành dừng có kế hoạch — seed tránh bằng cách bớt ca thay vì ghi dừng; nhật ký ca chưa gắn với lệnh sản xuất nên chưa đối chiếu sản lượng ca với sản lượng nhập kho tự động. **Số liệu seed là synthetic**: OEE ~81% minh họa cách tính, không phải hiệu suất nhà máy thật.
- **Giá thành và giá vốn:** nhân công, khấu hao, chi phí chung nhập tay theo từng lệnh (giá thành định mức theo lệnh), chưa phân bổ cuối kỳ và chưa tính chênh lệch. Seeder lịch sử tính giá vốn xuất bán theo giá thành lô (D038), còn app dùng bình quân theo kho (D028), nên giá vốn lịch sử không tái lập đúng được bằng quy tắc của app.
- **Dữ liệu demo:** sản lượng tốt năm 2025 là 6.211 tấn (~518 tấn/tháng, ~51% công suất thiết kế 1.007 tấn/tháng); 12 tháng gần nhất 6.590 tấn (~55%), do seed có xu hướng tăng nhẹ.
- **Kỳ ghi sổ:** chỉ trình duyệt/ghi sổ chứng từ kho và cấp phát có ngày trong tháng hiện tại hoặc tháng trước, không ở tương lai (`PostingPeriodPolicy`). Chứng từ xuất lùi ngày phải đủ tồn tại mọi ngày từ ngày chứng từ đến nay (cả theo lô), nên tồn lịch sử không âm. Đây là khóa sổ theo lịch: chưa có màn hình để kế toán chủ động khóa/mở kỳ, và giá vốn của chứng từ lùi ngày vẫn lấy bình quân tại lúc ghi sổ. Đơn bán có ngày ngoài kỳ mở bị chặn ngay khi xác nhận. Database demo để quá 1–2 tháng thì các chứng từ mẫu đang chờ ghi sổ sẽ rơi vào kỳ đã khóa — chạy `tools\reset-db.ps1` trước khi demo. "Hôm nay" lấy theo giờ máy chủ (`DateTime.Today`); triển khai trên máy chủ UTC cần đổi sang múi giờ Việt Nam.
- **Trợ lý hỏi dữ liệu:** mới là khung. Chế độ offline chỉ trả lời 10 câu mẫu theo từ khóa; chưa có provider LLM (chưa có API key), chưa có RAG trên tài liệu và hội thoại nhiều lượt. Quyền xem chia theo view, chưa lọc theo dòng (kho/chi nhánh). Truy vấn nặng chỉ bị giới hạn bằng timeout, giới hạn đồng thời và rate limit, chưa ước lượng chi phí trước khi chạy. Khi chưa cấu hình login chỉ đọc, câu hỏi mẫu chạy bằng kết nối chính, nhưng vẫn qua cổng kiểm tra và rollback.
- **Mua hàng & kiểm kê:** chưa có thanh toán/công nợ nhà cung cấp, hóa đơn mua vào, MOQ/đơn vị đóng gói hay nhiều đơn vị tính; một đơn mua giao về một kho. Kiểm kê chưa quản lý serial, chưa chia khu vực/người đếm và chưa có đếm mù (người đếm vẫn thấy tồn sổ); view 16–17 chưa đưa vào mô hình PBIP.
- Kiểm thử tự động phủ 272 kịch bản C# + 10 test Python; chưa có test tải lớn cho toàn bộ giao diện Razor.
- Có thể bổ sung: thông báo email/push, báo cáo giá thành đầy đủ, nhập Excel cho chứng từ xuất/điều chuyển.

Lộ trình chi tiết theo từng giai đoạn: [`docs/ROADMAP.md`](docs/ROADMAP.md).

Kế hoạch đợt bổ sung trước thử nghiệm — đơn mua hàng (3.6) + kiểm kê theo lô (3.7): [`docs/PLAN-MuaHang-KiemKe.md`](docs/PLAN-MuaHang-KiemKe.md).

Khung trợ lý hỏi dữ liệu (3.5) — DoD, luật an toàn SQL và cách cắm LLM: [`docs/PLAN-3.5-TroLyHoiDuLieu.md`](docs/PLAN-3.5-TroLyHoiDuLieu.md).

Kế hoạch chi tiết khung chứng từ in ký & hóa đơn (2.8/2.9): [`docs/PLAN-2.8-ChungTuInKy.md`](docs/PLAN-2.8-ChungTuInKy.md) — mẫu chứng từ tham chiếu [`docs/references/hoadonmau.png`](docs/references/hoadonmau.png).

## Ghi chú

- Đây là dự án demo độc lập, không sao chép mã nguồn hay tài sản của BRAVO. Tên **Vinatex Phú Hưng** được dùng để mô phỏng bối cảnh ứng tuyển; dự án không phải hệ thống chính thức, không sử dụng logo/nhãn hiệu chính thức và không đại diện cho công ty.
- Logo/icon được sinh bằng script `tools/Generate-PwaIcons.ps1`.
- Các thư viện mã nguồn mở giữ bản quyền của tác giả tương ứng.
