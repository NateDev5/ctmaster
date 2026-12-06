namespace CTMaster.Web.Services;
public static class Routes { public const string Token="api/auth/token", Venues="api/venues", Categories="api/categories", Mine="api/reservations/mine", Reservations="api/reservations", AdminVenues="api/venues", AdminReservations="api/admin/reservations"; public static string Action(string root,int id,string action)=>$"{root}/{id}/{action}"; }
