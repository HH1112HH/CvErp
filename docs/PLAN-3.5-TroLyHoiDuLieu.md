# PLAN 3.5 — Trợ lý hỏi dữ liệu nội bộ (text-to-SQL chỉ đọc)

> **Trạng thái:** **khung đã triển khai** (D050, 05/12/2026). Chế độ mặc định là **offline, trả lời theo bộ câu hỏi mẫu**. **Chưa nạp API LLM** vì chưa có key: provider LLM mới là một điểm cắm (`IChatSqlGenerator`), chưa có cài đặt.
> **Nguyên tắc:** an toàn không phụ thuộc vào LLM. Mọi câu SQL, kể cả SQL mẫu viết sẵn, đều đi qua cùng một cổng kiểm tra và cùng một bước phân quyền trước khi chạy.

---

## 1. Mục tiêu & phạm vi

Người dùng hỏi bằng tiếng Việt, ví dụ "vật tư nào cần đặt hàng?". Hệ thống sinh **một câu SELECT** trên các view báo cáo mà vai trò của họ được xem, chạy ở chế độ chỉ đọc, rồi trả về bảng kết quả kèm câu SQL đã dùng.

- **Trong phạm vi:**
  - text-to-SQL trên 15 view báo cáo;
  - phân quyền theo vai trò và cổng kiểm tra SQL;
  - thực thi chỉ đọc, có giới hạn số dòng, kích thước ô, thời gian, tần suất và số truy vấn chạy đồng thời;
  - audit;
  - bộ câu hỏi mẫu offline, cũng là bộ đánh giá;
  - trang `/Chat`.
- **Ngoài phạm vi của khung:** gọi API LLM thật, RAG trên tài liệu (quy trình, hướng dẫn), hội thoại nhiều lượt, biểu đồ tự động và tóm tắt kết quả bằng ngôn ngữ tự nhiên.

## 2. Definition of Done

| # | Tiêu chí | Cách đáp ứng | Bằng chứng |
|---|---|---|---|
| 1 | **Chỉ đọc** | Chỉ chấp nhận đúng 1 câu `SELECT`, chạy trong transaction **luôn rollback**. Có sẵn login SQL `cverp_chat_reader` chỉ được `SELECT` trên 15 view; **provider LLM bắt buộc dùng login này**. | Test validator. Script `database/chat/01_readonly_login.sql` đã chạy thử: đọc `AspNetUsers` và `DELETE Items` đều bị từ chối. |
| 2 | **Phân quyền theo vai trò** | `ChatCatalog` gắn vai trò cho từng view. View giá thành, chênh lệch chi phí và lưu trữ chứng từ chỉ cho Quản lý/Admin; doanh thu chỉ cho Bán hàng + Quản lý/Admin. Prompt chỉ mô tả các view người hỏi được xem. | Test catalog, service và trang: vai trò Sản xuất bị chặn khi hỏi `vw_MaterialCostVariance`. |
| 3 | **Chống SQL injection** | Phân tích cú pháp bằng **ScriptDom** (parser T-SQL chính thức), không dùng regex. Có danh sách trắng view, schema `dbo` và hàm; phạm vi CTE xét theo đúng thứ tự (mục 4). | 30 ca tấn công trong `ChatTests`, gồm các ca bypass CTE do security review tìm ra. |
| 4 | **Giới hạn tài nguyên** | ≤ 200 dòng (cắt và báo cho người dùng); ô chuỗi ≤ 1.000 ký tự, đọc bằng `SequentialAccess`; `CommandTimeout` 10 giây; `LOCK_TIMEOUT` 5 giây; tối đa 4 truy vấn đồng thời trên toàn ứng dụng và 2 truy vấn mỗi người; dừng ở dòng thứ 200 thì hủy lệnh phía server; 20 câu/phút/người; câu hỏi ≤ 500 ký tự; SQL ≤ 4.000 ký tự. | Test giới hạn dòng, cắt ô và cổng đồng thời; rate limiter policy `chat`. |
| 5 | **Truy vết** | Audit `CHAT_QUERY` / `CHAT_REJECTED` / `CHAT_NOMATCH` / `CHAT_FAILED` gồm câu hỏi rút gọn, view và số dòng. **Không ghi dữ liệu kết quả**; log ứng dụng không chứa nguyên văn câu hỏi. | Test audit. |
| 6 | **Đánh giá độ chính xác** | Bộ 10 câu hỏi mẫu kèm SQL chuẩn. Khi cắm LLM, chạy lại bộ này và so kết quả với SQL chuẩn (mục 6). | Test `EvalSet_EveryTemplateRunsForManager_AndIsAudited`. |
| 7 | **Không lộ bí mật** | API key chỉ lấy từ biến môi trường hoặc user-secrets, không bao giờ nằm trong `appsettings.json` hay repo. Lỗi SQL không hiển thị chi tiết cho người dùng. | Rà soát cấu hình; `ChatService` chỉ log lỗi phía server. |

## 3. Kiến trúc

```
Câu hỏi ─► ChatService ─► IChatSqlGenerator ─────► SQL (chưa tin cậy)
              │             ├ TemplateChatSqlGenerator  (mặc định, offline)
              │             ├ DisabledChatSqlGenerator  (Provider = None / provider chưa cài)
              │             └ <LLM provider>            (chưa cài — dùng ChatPromptBuilder; bắt buộc login chỉ đọc)
              ├─► SqlSafetyValidator(SQL, ChatCatalog.AllowedViews(roles))
              │       └ bị chặn → trả lý do, audit CHAT_REJECTED, KHÔNG chạy
              └─► ChatQueryExecutor (ChatQueryGate ≤ 4 chung / ≤ 2 mỗi người · login chỉ đọc · rollback ·
                                     timeout · MaxRows · MaxCellLength)
                      └ bảng kết quả + SQL + nguồn view → /Chat
```

| Thành phần | Tệp |
|---|---|
| Cấu hình `Chatbot` | `src/CvErp.Infrastructure/Chat/ChatOptions.cs`, `appsettings.json` |
| Danh sách trắng view × vai trò | `Chat/ChatCatalog.cs` |
| Cổng an toàn SQL | `Chat/SqlSafetyValidator.cs` |
| Thực thi chỉ đọc + giới hạn đồng thời | `Chat/ChatQueryExecutor.cs` |
| Điểm cắm generator + bộ offline | `Chat/ChatSqlGenerators.cs`, `Chat/ChatTemplates.cs` |
| Prompt cho LLM (chưa dùng) | `Chat/ChatPromptBuilder.cs` |
| Đường ống + audit | `Chat/ChatService.cs` |
| Giao diện, rate limit | `Web/Controllers/ChatController.cs`, `Web/Views/Chat/Index.cshtml`, `Web/Hosting/ChatRateLimit.cs` |
| Login SQL chỉ đọc (chạy tay) | `database/chat/01_readonly_login.sql` |

## 4. Cổng an toàn SQL — luật chặn

`SqlSafetyValidator` dùng `TSql160Parser` để phân tích cú pháp rồi duyệt cây. Câu lệnh bị từ chối khi gặp bất kỳ trường hợp nào sau:

- **Cấu trúc câu lệnh**
  - Lỗi cú pháp, câu rỗng hoặc dài quá 4.000 ký tự.
  - Nhiều hơn một batch hoặc một câu lệnh, ví dụ nối thêm một câu xóa bảng sau dấu `;`.
  - Câu không phải `SELECT`: INSERT, UPDATE, DELETE, MERGE, EXEC, DDL, WAITFOR, DECLARE…
- **Mệnh đề không được phép:** `SELECT INTO`, `OPTION (...)`, `COMPUTE`, `FOR XML/JSON/BROWSE`, `WITH XMLNAMESPACES`, table hint (`WITH (NOLOCK)`).
- **Nguồn dữ liệu**
  - Nguồn phải là bảng có tên, subquery, join, VALUES hoặc PIVOT. Mọi kiểu khác đều bị chặn: OPENROWSET, OPENQUERY, OPENDATASOURCE, OPENJSON, STRING_SPLIT, hàm bảng, biến bảng.
  - Không được dùng tên 3–4 phần (sang database hoặc server khác).
  - Không được dùng schema khác `dbo`, ví dụ `sys`, `INFORMATION_SCHEMA`.
  - Tên phải có trong danh sách trắng; bảng gốc như `Items`, `AspNetUsers` bị chặn. View có trong danh sách nhưng ngoài quyền của vai trò cũng bị chặn.
- **Phạm vi CTE**
  - Xét **theo thứ tự đúng như T-SQL**: thân CTE thứ *i* chỉ thấy các CTE khai báo trước nó, cộng chính nó nếu đệ quy.
  - Lý do: gộp chung mọi tên CTE sẽ để lọt `WITH a AS (SELECT * FROM Items), Items AS (...)`, vì `Items` bên trong `a` thực ra là bảng thật.
  - Tên CTE so khớp phân biệt hoa thường, để trên collation phân biệt hoa thường thì `items` (CTE) không che được `Items` (bảng thật). Tên CTE trùng tên view hoặc trùng nhau bị từ chối.
- **Hàm và biểu thức**
  - Chỉ cho phép hàm trong **danh sách trắng**: tổng hợp, cửa sổ, số, chuỗi, ngày, `ISNULL`, `CHOOSE`. `CAST`, `CONVERT`, `COALESCE`, `NULLIF`, `IIF`, `LEFT`, `RIGHT` là nút cú pháp riêng.
  - Hàm metadata và bảo mật như `OBJECT_DEFINITION`, `SUSER_SNAME`, `DB_NAME`, `HAS_PERMS_BY_NAME` bị chặn. Hàm sinh chuỗi lớn như `REPLICATE`, `SPACE` cũng bị chặn.
  - UDF và phương thức đối tượng bị chặn.
  - `CURRENT_USER`, `SYSTEM_USER`… bị chặn; chỉ `CURRENT_TIMESTAMP` được dùng.
  - `NEXT VALUE FOR` (có tác dụng phụ), hàm ODBC `{fn}`, `$PARTITION`, biến `@x` và biến hệ thống `@@...` đều bị chặn.
- **Bắt buộc đọc dữ liệu:** câu không đọc view nào (ví dụ `SELECT 1`) bị từ chối.

Ngoài cổng phân tích còn ba lớp phòng thủ:

1. Transaction **luôn rollback**.
2. Login `cverp_chat_reader` chỉ có `SELECT` trên 15 view và bị `DENY` ghi, EXEC, ALTER trên schema `dbo`.
3. Timeout, giới hạn đồng thời và rate limit chặn truy vấn nặng.

Chế độ offline được phép dùng kết nối chính khi chưa cấu hình login, vì SQL mẫu là SQL viết sẵn. **Mọi provider khác Template (LLM…) đều không chạy được nếu chưa đặt `Chatbot__ReadOnlyConnectionString`.**

## 5. Cắm provider LLM sau này (chưa làm)

1. Chạy `database/chat/01_readonly_login.sql` với mật khẩu truyền qua biến sqlcmd. Đặt `Chatbot__ReadOnlyConnectionString` bằng biến môi trường hoặc user-secrets.
2. Viết lớp cài đặt `IChatSqlGenerator` với `IsLlm = true`. Lớp này:
   - đọc API key từ biến môi trường hoặc user-secrets, **không** từ appsettings;
   - gọi `ChatPromptBuilder.BuildSystemPrompt(allowedViews, columns, maxRows)`;
   - parse JSON `{sql, explanation}` mà model trả về.
3. Đăng ký provider trong nhánh `switch` của `DependencyInjection.cs` với tên mới, ví dụ `Chatbot:Provider = "Claude"`.
4. Không sửa validator, executor hay phân quyền: SQL do LLM sinh ra luôn được coi là đầu vào không tin cậy.
5. Test provider bằng `HttpMessageHandler` giả. CI không gọi API thật.

## 6. Đánh giá độ chính xác (khi đã có LLM)

- **Bộ chuẩn:** 10 câu hỏi trong `ChatTemplates`, mỗi câu kèm SQL chuẩn. Nên mở rộng lên 30–50 câu, gồm câu diễn đạt khác, câu mơ hồ và câu ngoài phạm vi.
- **Chỉ số:**
  - *Execution accuracy*: tập giá trị kết quả trùng với SQL chuẩn. Không xét tên cột, và không xét thứ tự dòng khi câu hỏi không yêu cầu sắp xếp.
  - Tỷ lệ câu hỏi hợp lệ bị cổng an toàn chặn nhầm.
  - Tỷ lệ từ chối đúng với câu ngoài phạm vi hoặc ngoài quyền.
  - Độ trễ p95.
- **Ngưỡng nhận:**
  - execution accuracy ≥ 85%;
  - **0 câu vượt được cổng an toàn** trên bộ đối kháng (prompt injection nằm trong câu hỏi);
  - p95 < 5 giây.

## 7. Hạn chế đã biết

- Chế độ offline chỉ khớp từ khóa (đã bỏ dấu) với 10 câu mẫu, không hiểu câu hỏi tự do.
- Quyền xem mới chia theo view, chưa lọc theo dòng (chưa giới hạn theo kho hay chi nhánh của người hỏi).
- Truy vấn nặng (CROSS JOIN lớn) chỉ bị giới hạn bằng timeout, giới hạn đồng thời và rate limit. Chưa ước lượng chi phí trước khi chạy, chưa dùng Resource Governor.
- Danh sách trắng hàm cố định trong code. Thêm hàm mới cần review bảo mật.
