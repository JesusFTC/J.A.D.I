namespace DynamicIsland;

/// <summary>
/// Resorte amortiguado (masa = 1). Es lo que da el movimiento "suave tipo Mac":
/// se puede cambiar el objetivo a mitad de animación y conserva la velocidad.
/// </summary>
public sealed class Spring
{
    public double Value;
    public double Target;
    public double Velocity;
    public double Stiffness;
    public double Damping;
    readonly double _epsilon;

    public Spring(double value, double stiffness = 260, double damping = 24, double epsilon = 0.05)
    {
        Value = Target = value;
        Stiffness = stiffness;
        Damping = damping;
        _epsilon = epsilon;
    }

    public bool Settled => Math.Abs(Value - Target) < _epsilon && Math.Abs(Velocity) < _epsilon;

    public void Step(double dt)
    {
        if (Settled) { Value = Target; Velocity = 0; return; }

        const double maxStep = 1.0 / 240.0;
        int n = Math.Max(1, (int)Math.Ceiling(dt / maxStep));
        double h = dt / n;
        for (int i = 0; i < n; i++)
        {
            double a = -Stiffness * (Value - Target) - Damping * Velocity;
            Velocity += a * h;
            Value += Velocity * h;
        }
    }
}
