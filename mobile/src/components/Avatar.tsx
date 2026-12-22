import { StyleSheet, Text, View } from "react-native";
import { Image } from "expo-image";
import { useTranslation } from "react-i18next";

import { colors } from "../constants/theme";
import { initials } from "../utils/format";

type Props = {
    name: string;
    imageUrl?: string | null;
    size?: number;
    onError?: () => void;
};

export function Avatar({ name, imageUrl, size = 32, onError }: Props) {
    const { t } = useTranslation();
    const dimension = { width: size, height: size, borderRadius: size / 2 };

    if (imageUrl) {
        return (
            <Image
                source={{ uri: imageUrl }}
                style={[styles.base, dimension]}
                contentFit="cover"
                accessibilityLabel={t("account.profilePhotoA11y", { name })}
                onError={onError}
            />
        );
    }

    return (
        <View style={[styles.base, styles.fallback, dimension]}>
            <Text style={[styles.initials, { fontSize: size * 0.38 }]}>
                {initials(name)}
            </Text>
        </View>
    );
}

const styles = StyleSheet.create({
    base: {
        backgroundColor: colors.muted,
    },
    fallback: {
        alignItems: "center",
        justifyContent: "center",
        backgroundColor: colors.primaryLight,
    },
    initials: {
        color: colors.primary,
        fontWeight: "700",
    },
});
