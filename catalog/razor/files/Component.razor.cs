using Microsoft.AspNetCore.Components;

namespace {{Namespace}};

public partial class {{Name}}{{TypeList}}
{
#each (Member in Members)
    [Parameter] public {{Member.Type}} {{Member.Name}} { get; set; }
#endeach
}
