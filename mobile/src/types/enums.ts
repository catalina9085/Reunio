// These string unions mirror the C# enums in backend/Models/Enums.
// The API serialises enums as strings (JsonStringEnumConverter).

export type PostType = "Lost" | "Found";

export type AnimalSpecies = "Dog" | "Cat" | "Other" | "Unknown";

export type PostStatus = "Active" | "Resolved";

export type OrganizationType = "NGO" | "VeterinaryClinic";

export type NotificationType = "PossibleMatch" | "ReportUpdate" | "Activity";

export type ReportReason =
    | "IncorrectInformation"
    | "Spam"
    | "InappropriateContent"
    | "Other";

export type UrgencyLevel = "Low" | "Moderate" | "High";

export type DatePeriod = "Today" | "Last7Days" | "Last30Days";

export type MatchConfidence = "Possible" | "Likely";
