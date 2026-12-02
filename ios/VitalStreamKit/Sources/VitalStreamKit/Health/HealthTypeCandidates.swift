/// HealthKit sample types that the VS1 type-group map does not list, as far as this app knows them. The diagnostics
/// screen checks those the app already has read access to for data, so a type worth adding to the map shows up; it
/// never asks for access to them. Only identifiers this system knows are used.
public enum HealthTypeCandidates {
    static let names: [String] = quantities.map { "HKQuantityTypeIdentifier" + $0 }
        + categories.map { "HKCategoryTypeIdentifier" + $0 }

    private static let quantities = [
        "CrossCountrySkiingSpeed", "EstimatedWorkoutEffortScore", "PaddleSportsSpeed", "RowingSpeed",
        "WorkoutEffortScore",
    ]

    private static let categories = [
        "AbdominalCramps", "Acne", "AppetiteChanges", "BladderIncontinence", "Bloating", "BreastPain",
        "ChestTightnessOrPain", "Chills", "Constipation", "Coughing", "Diarrhea", "Dizziness", "DrySkin", "Fainting",
        "Fatigue", "Fever", "GeneralizedBodyAche", "HairLoss", "Headache", "Heartburn", "HotFlashes", "LossOfSmell",
        "LossOfTaste", "LowerBackPain", "MemoryLapse", "MoodChanges", "Nausea", "NightSweats", "PelvicPain",
        "RapidPoundingOrFlutteringHeartbeat", "RunnyNose", "ShortnessOfBreath", "SinusCongestion", "SkippedHeartbeat",
        "SleepChanges", "SoreThroat", "VaginalDryness", "Vomiting", "Wheezing", "HandwashingEvent",
        "ToothbrushingEvent", "SleepApneaEvent", "EnvironmentalAudioExposureEvent",
    ]

    /// The candidates this system knows and the map does not list.
    public static var unmapped: [String] {
        names.filter { VS1TypeGroups.group(of: $0) == nil && HealthTypeCatalog.sampleType(named: $0) != nil }.sorted()
    }
}
