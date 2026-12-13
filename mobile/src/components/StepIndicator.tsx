import { StyleSheet, Text, View } from "react-native";
import { useTranslation } from "react-i18next";

import { colors, spacing, typography } from "../constants/theme";

type Props = {
    step: 1 | 2;
    total?: number;
    label: string;
    accent: string;
};

export function StepIndicator({ step, total = 2, label, accent }: Props) {
    const { t } = useTranslation();

    return (
        <View
            style={styles.container}
            accessibilityLabel={t("newReport.stepA11y", { step, total, label })}
        >
            <View style={styles.bars}>
                {Array.from({ length: total }, (_, index) => (
                    <View
                        key={index}
                        style={[
                            styles.bar,
                            { backgroundColor: index < step ? accent : colors.border },
                        ]}
                    />
                ))}
            </View>
            <Text style={styles.text}>{t("newReport.step", { step, total, label })}</Text>
        </View>
    );
}

const styles = StyleSheet.create({
    container: {
        gap: spacing.sm,
    },
    bars: {
        flexDirection: "row",
        gap: spacing.xs + 2,
    },
    bar: {
        flex: 1,
        height: 4,
        borderRadius: 2,
    },
    text: {
        ...typography.label,
        color: colors.secondaryText,
    },
});
