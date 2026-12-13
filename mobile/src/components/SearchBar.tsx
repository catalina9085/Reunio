import { Pressable, StyleSheet, TextInput, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { useTranslation } from "react-i18next";

import { colors, radius, spacing, typography } from "../constants/theme";

type Props = {
    value: string;
    onChangeText: (value: string) => void;
    placeholder?: string;
    onSubmit?: () => void;
    onFocus?: () => void;
};

export function SearchBar({
    value,
    onChangeText,
    placeholder: placeholderProp,
    onSubmit,
    onFocus,
}: Props) {
    const { t } = useTranslation();
    const placeholder = placeholderProp ?? t("common.search");

    return (
        <View style={styles.box}>
            <Ionicons name="search" size={20} color={colors.secondaryText} />
            <TextInput
                style={styles.input}
                value={value}
                onChangeText={onChangeText}
                placeholder={placeholder}
                placeholderTextColor={colors.secondaryText}
                returnKeyType="search"
                onSubmitEditing={onSubmit}
                onFocus={onFocus}
                autoCorrect={false}
                accessibilityLabel={placeholder}
            />
            {value.length > 0 && (
                <Pressable
                    onPress={() => onChangeText("")}
                    hitSlop={10}
                    accessibilityRole="button"
                    accessibilityLabel={t("common.clearSearch")}
                >
                    <Ionicons
                        name="close-circle"
                        size={20}
                        color={colors.secondaryText}
                    />
                </Pressable>
            )}
        </View>
    );
}

const styles = StyleSheet.create({
    box: {
        flex: 1,
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.sm,
        paddingHorizontal: spacing.md,
        height: 48,
        backgroundColor: colors.surface,
        borderRadius: radius.md,
        borderWidth: 1,
        borderColor: colors.border,
    },
    input: {
        ...typography.body,
        flex: 1,
        color: colors.text,
        paddingVertical: 0,
    },
});
