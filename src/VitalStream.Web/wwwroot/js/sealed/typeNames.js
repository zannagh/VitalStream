// TypeNames.For of the server's pages: a readable name for a sample type. The fixture lists the name of every type the
// server knows, so a change on either side shows.
const PREFIXES = ["HKQuantityTypeIdentifier", "HKCategoryTypeIdentifier", "HKCorrelationTypeIdentifier", "HKDataTypeIdentifier", "VitalStreamContext"];

const OWN = new Map(Object.entries({
  AppleExerciseTime: "Exercise time", AppleMoveTime: "Move time", AppleSleepingBreathingDisturbances: "Breathing disturbances in sleep",
  AppleSleepingWristTemperature: "Wrist temperature in sleep", AppleStandHour: "Stand hours", AppleStandTime: "Stand time",
  AppleWalkingSteadiness: "Walking steadiness", AppleWalkingSteadinessEvent: "Walking steadiness event", BasalEnergyBurned: "Resting energy",
  ActiveEnergyBurned: "Active energy", BodyMass: "Weight", BodyMassIndex: "Body mass index (BMI)", DietaryFatTotal: "Fat, total",
  DietaryFatSaturated: "Fat, saturated", DietaryFatMonounsaturated: "Fat, monounsaturated", DietaryFatPolyunsaturated: "Fat, polyunsaturated",
  DietaryEnergyConsumed: "Energy eaten", DistanceWalkingRunning: "Walking and running distance",
  ForcedExpiratoryVolume1: "Forced expiratory volume (FEV1)", HeartRateVariabilitySDNN: "Heart rate variability (SDNN)",
  OxygenSaturation: "Blood oxygen", SleepAnalysis: "Sleep", StepCount: "Steps", UVExposure: "UV exposure", VO2Max: "Cardio fitness (VO2 max)",
  DietaryVitaminA: "Vitamin A", DietaryVitaminB6: "Vitamin B6", DietaryVitaminB12: "Vitamin B12", DietaryVitaminC: "Vitamin C",
  DietaryVitaminD: "Vitamin D", DietaryVitaminE: "Vitamin E", DietaryVitaminK: "Vitamin K", Wifi: "Wi-Fi",
  HKWorkoutTypeIdentifier: "Workouts", HKWorkoutRouteTypeIdentifier: "Workout routes",
  VitalStreamSummaryActivity: "Hourly summaries of activity", VitalStreamSummaryBody: "Hourly summaries of body measurements",
  VitalStreamSummaryVitals: "Hourly summaries of vitals", VitalStreamSummarySleep: "Hourly summaries of sleep",
  VitalStreamSummaryNutrition: "Hourly summaries of nutrition", VitalStreamSummaryReproductive: "Hourly summaries of reproductive health",
}));

export function typeName(type) {
  const prefix = PREFIXES.find((p) => type.startsWith(p) && type.length > p.length);
  let rest = prefix ? type.slice(prefix.length) : type;
  if (OWN.has(rest)) return OWN.get(rest);
  if (!prefix) return type;
  if (rest.startsWith("Dietary") && rest.length > "Dietary".length) rest = rest.slice("Dietary".length);
  const words = rest.replace(/(?<=[a-z0-9])(?=[A-Z])/g, " ");
  return words.slice(0, 1).toUpperCase() + words.slice(1).toLowerCase();
}
