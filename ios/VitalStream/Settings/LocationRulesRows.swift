import CoreMotion
import SwiftUI
import UIKit
import VitalStreamKit

/// How much location the phone records: the preset picker with a battery note, the custom rule, the Motion & Fitness
/// explanation before its prompt, and the diagnostics row. Battery saver is the default and needs no extra permission.
struct LocationRulesRows: View {
    @State private var preset = ContextSettings.locationRules.preset
    @State private var asksMotion: LocationPreset?
    @State private var motionOff = MotionPermission.status == .denied || MotionPermission.status == .restricted

    var body: some View {
        Picker("Location detail", selection: Binding(get: { preset }, set: choose)) {
            ForEach(LocationPreset.allCases, id: \.self) { choice in
                Text(Self.name(choice)).tag(choice)
            }
        }
        Text(Self.note(preset)).font(.footnote).foregroundStyle(.secondary)
        if preset == .custom {
            NavigationLink("Custom rule") {
                CustomRuleEditor()
            }
        }
        if motionOff && preset != .batterySaver {
            Label("""
                Motion & Fitness is off for VitalStream in iOS Settings, so walks and rides are never noticed: only \
                moves, visits and Wi-Fi fixes are recorded, as with Battery saver. Turn it on under Privacy & Security \
                → Motion & Fitness.
                """, systemImage: "exclamationmark.triangle")
                .font(.footnote)
        }
        LocationDiagnosticsRow()
            // The owner may change the permission in iOS Settings and come back.
            .onReceive(NotificationCenter.default.publisher(for: UIApplication.didBecomeActiveNotification)) { _ in
                motionOff = MotionPermission.status == .denied || MotionPermission.status == .restricted
            }
            .alert("Motion & Fitness", isPresented: Binding(get: { asksMotion != nil }, set: { if !$0 { asksMotion = nil } }), presenting: asksMotion) { chosen in
                Button("Continue") {
                    Task {
                        _ = await MotionPermission.request()
                        apply(chosen)
                    }
                }
                Button("Cancel", role: .cancel) {}
            } message: { _ in
                Text("""
                    To notice a walk, run or ride, VitalStream reads the motion your iPhone already records. It uses it \
                    only to decide when to record, on this iPhone, and never uploads it. iOS asks you next.
                    """)
            }
    }

    static func name(_ preset: LocationPreset) -> String {
        switch preset {
        case .batterySaver: "Battery saver"
        case .balanced: "Balanced"
        case .detailed: "Detailed during activity"
        case .custom: "Custom"
        }
    }

    static func note(_ preset: LocationPreset) -> String {
        let line = switch preset {
        case .batterySaver: "Moves, visits and Wi-Fi fixes only. Under 1 % battery a day."
        case .balanced: "Also a point every minute or 100 m during walks, runs and rides, up to 1 hour a day. About 1–3 % battery a day."
        case .detailed: "Also a precise point every 10 s or 15 m during walks, runs and rides, up to 3 hours a day. About 4–8 % battery per hour of activity."
        case .custom: "Your own rule. Battery use depends on it."
        }
        return preset == .batterySaver ? line : line + " Estimates until measured; works while the app is closed only with “Allow in the background”."
    }

    // Battery saver needs nothing; another preset explains Motion & Fitness first if iOS has not asked yet.
    private func choose(_ next: LocationPreset) {
        if next != .batterySaver, MotionPermission.isAvailable, MotionPermission.status == .notDetermined {
            asksMotion = next
        } else {
            apply(next)
        }
    }

    private func apply(_ next: LocationPreset) {
        let custom = ContextSettings.locationRules.customRule ?? LocationPreset.balanced.rule
        guard let settings = try? LocationRuleSettings(preset: next, customRule: custom) else {
            return
        }
        ContextSettings.locationRules = settings
        preset = next
        motionOff = MotionPermission.status == .denied || MotionPermission.status == .restricted
        AppServices.shared.context.locationRulesChanged()
    }
}
