import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native'
import { colors, radius } from '../theme'

/** @param secondary A less important action, e.g. "Cancel". */
export function Button({ title, onPress, busy = false, disabled = false, secondary = false }) {
  const inactive = busy || disabled
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ disabled: inactive, busy }}
      disabled={inactive}
      onPress={onPress}
      style={({ pressed }) => [styles.button, secondary && styles.secondary, (pressed || inactive) && styles.dimmed]}
    >
      {busy ? <ActivityIndicator color={colors.surface} /> : <Text style={[styles.buttonText, secondary && styles.secondaryText]}>{title}</Text>}
    </Pressable>
  )
}

export function Title({ children }) {
  return <Text accessibilityRole="header" style={styles.title}>{children}</Text>
}

export function ErrorMessage({ children }) {
  return children ? <Text accessibilityRole="alert" style={styles.error}>{children}</Text> : null
}

/** A label with a value, one below the other. */
export function Detail({ label, value }) {
  return (
    <View style={styles.detail}>
      <Text style={styles.label}>{label}</Text>
      <Text selectable style={styles.value}>{value}</Text>
    </View>
  )
}

const styles = StyleSheet.create({
  button: { minHeight: 48, marginTop: 12, paddingHorizontal: 16, alignItems: 'center', justifyContent: 'center', backgroundColor: colors.accent, borderRadius: radius },
  buttonText: { color: colors.surface, fontSize: 16, fontWeight: '500' },
  secondary: { backgroundColor: 'transparent', borderWidth: 1, borderColor: colors.border },
  secondaryText: { color: colors.accent },
  dimmed: { opacity: 0.6 },
  title: { marginBottom: 16, color: colors.text, fontSize: 22, fontWeight: '600' },
  error: { marginTop: 12, color: colors.danger, fontSize: 15, lineHeight: 21 },
  detail: { marginBottom: 14 },
  label: { color: colors.muted, fontSize: 13 },
  value: { color: colors.text, fontSize: 16 },
})
