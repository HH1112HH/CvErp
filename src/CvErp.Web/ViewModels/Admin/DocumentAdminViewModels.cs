using System.ComponentModel.DataAnnotations;
using CvErp.Domain.Entities;

namespace CvErp.Web.ViewModels.Admin;

public class CompanyProfileListViewModel
{
    public CompanyProfile? Current { get; set; }
    public List<CompanyProfile> Versions { get; set; } = new();
}

public class CompanyProfileEditModel
{
    [Required(ErrorMessage = "Vui lòng nhập tên công ty.")]
    [StringLength(250)]
    [Display(Name = "Tên công ty")]
    public string Name { get; set; } = string.Empty;

    [StringLength(100)]
    [Display(Name = "Tên viết tắt")]
    public string? ShortName { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập mã số thuế.")]
    [StringLength(30)]
    [Display(Name = "Mã số thuế")]
    public string TaxCode { get; set; } = string.Empty;

    [StringLength(300)]
    [Display(Name = "Địa chỉ")]
    public string? Address { get; set; }

    [StringLength(50)]
    [Display(Name = "Điện thoại")]
    public string? Phone { get; set; }

    [StringLength(50)]
    [Display(Name = "Fax")]
    public string? Fax { get; set; }

    [EmailAddress(ErrorMessage = "Email không hợp lệ.")]
    [StringLength(150)]
    [Display(Name = "Email")]
    public string? Email { get; set; }

    [StringLength(150)]
    [Display(Name = "Website")]
    public string? Website { get; set; }

    [StringLength(150)]
    [Display(Name = "Ngân hàng")]
    public string? BankName { get; set; }

    [StringLength(60)]
    [Display(Name = "Số tài khoản")]
    public string? BankAccount { get; set; }

    [StringLength(150)]
    [Display(Name = "Người đại diện")]
    public string? RepresentativeName { get; set; }

    [StringLength(100)]
    [Display(Name = "Chức danh người đại diện")]
    public string? RepresentativeTitle { get; set; }

    [StringLength(300)]
    [Display(Name = "Đường dẫn logo")]
    public string? LogoPath { get; set; }

    [Required(ErrorMessage = "Vui lòng chọn ngày hiệu lực.")]
    [Display(Name = "Hiệu lực từ ngày")]
    public DateOnly EffectiveFrom { get; set; } = DateOnly.FromDateTime(DateTime.Today);
}

public class DepartmentCreateModel
{
    [Required(ErrorMessage = "Vui lòng nhập mã phòng ban.")]
    [StringLength(30)]
    [Display(Name = "Mã phòng ban")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập tên phòng ban.")]
    [StringLength(150)]
    [Display(Name = "Tên phòng ban")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "Hiệu lực từ ngày")]
    public DateOnly EffectiveFrom { get; set; } = DateOnly.FromDateTime(DateTime.Today);
}

public class UserDepartmentAssignModel
{
    [Required(ErrorMessage = "Vui lòng chọn người dùng.")]
    [Display(Name = "Người dùng")]
    public string UserId { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng chọn phòng ban.")]
    [Display(Name = "Phòng ban")]
    public int DepartmentId { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập chức danh.")]
    [StringLength(150)]
    [Display(Name = "Chức danh")]
    public string JobTitle { get; set; } = string.Empty;

    [Display(Name = "Hiệu lực từ ngày")]
    public DateOnly EffectiveFrom { get; set; } = DateOnly.FromDateTime(DateTime.Today);
}

public class DepartmentListViewModel
{
    public List<Department> Departments { get; set; } = new();
    public List<UserDepartment> Assignments { get; set; } = new();
    public List<Microsoft.AspNetCore.Mvc.Rendering.SelectListItem> UserOptions { get; set; } = new();
    public DepartmentCreateModel NewDepartment { get; set; } = new();
    public UserDepartmentAssignModel NewAssignment { get; set; } = new();
}

public class DocumentTemplateEditModel
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string KindLabel { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập tên mẫu.")]
    [StringLength(200)]
    [Display(Name = "Tên mẫu")]
    public string Name { get; set; } = string.Empty;

    [Range(1, 10, ErrorMessage = "Số liên từ 1 đến 10.")]
    [Display(Name = "Số liên in")]
    public int CopiesCount { get; set; } = 1;

    [Display(Name = "Đang hoạt động")]
    public bool IsActive { get; set; } = true;

    public bool IsDefault { get; set; }

    [Display(Name = "Header (JSON)")]
    public string HeaderConfig { get; set; } = "{}";

    [Display(Name = "Thông tin bên bán / bên nhận (JSON)")]
    public string PartyConfig { get; set; } = "{}";

    [Display(Name = "Căn cứ pháp lý (JSON)")]
    public string LegalBasisFields { get; set; } = "[]";

    [Display(Name = "Cột bảng hàng hóa (JSON)")]
    public string TableColumns { get; set; } = "[]";

    [Display(Name = "Tổng tiền (JSON)")]
    public string TotalsConfig { get; set; } = "{}";

    [Display(Name = "Khối chữ ký (JSON)")]
    public string SignatureBlocks { get; set; } = "[]";

    [Display(Name = "Chân trang (JSON)")]
    public string FooterConfig { get; set; } = "{}";
}

public class DocumentTemplateCloneModel
{
    public int SourceId { get; set; }
    public string SourceCode { get; set; } = string.Empty;
    public string SourceName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mã mẫu mới.")]
    [StringLength(50)]
    [Display(Name = "Mã mẫu mới")]
    public string NewCode { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập tên mẫu mới.")]
    [StringLength(200)]
    [Display(Name = "Tên mẫu mới")]
    public string NewName { get; set; } = string.Empty;
}
